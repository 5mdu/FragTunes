using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace FragTunes
{
    /// <summary>What the sound bars show. Uses the best source available: real bass to treble, loudness, or a calm wave.</summary>
    static class Music
    {
        /// <summary>Fills the array with levels from bass to treble. False if the sound cannot be read.</summary>
        public static Func<double[], bool> Bands = bands => false;
        /// <summary>Loudness from 0 to 1, or -1 if unknown.</summary>
        public static Func<double> Loudness = () => -1;

        /// <summary>
        /// Moves the bars towards the music: up quickly, down gently. With "mirror" the bass sits in the middle.
        /// Returns false once nothing moves any more.
        /// </summary>
        public static bool Move(double[] bars, bool mirror, bool playing, double now, double dt)
        {
            int count = mirror ? bars.Length / 2 + 1 : bars.Length;
            var target = new double[count];
            if (playing && !Bands(target))
            {
                double loud = Loudness();
                for (int i = 0; i < count; i++)
                {
                    double x = i / (double)Math.Max(1, count - 1);
                    double wave = 0.5 + 0.5 * Math.Sin(now * (4.1 + 2.3 * x) + i * 1.7) * Math.Sin(now * 2.3 - i * 0.9);
                    target[i] = (loud < 0 ? 0.75 : loud) * (0.35 + 0.65 * wave) * (1 - 0.35 * x);
                }
            }
            double up = 1 - Math.Exp(-dt * 32), down = 1 - Math.Exp(-dt * 9);
            bool moved = false;
            for (int i = 0; i < bars.Length; i++)
            {
                double gap = target[mirror ? Math.Min(count - 1, Math.Abs(i - bars.Length / 2)) : i] - bars[i];
                if (Math.Abs(gap) < 0.004) continue;
                bars[i] += gap * (gap > 0 ? up : down);
                moved = true;
            }
            return moved;
        }
    }

    /// <summary>
    /// Splits the music into bass, mids and highs. Windows hands over the sound of the music app alone,
    /// so the game and the microphone are never heard. Nothing is stored: only the last fraction of a second is kept.
    /// </summary>
    class Spectrum
    {
        const int Size = 2048, Rate = 44100, Count = 48;
        const double Lowest = 45, Highest = 13000, Range = 38;

        readonly AudioLevel level;
        readonly object gate = new object();
        readonly float[] ring = new float[Size];
        readonly double[] re = new double[Size], im = new double[Size], window = new double[Size], cos = new double[Size / 2], sin = new double[Size / 2];
        readonly double[] bands = new double[Count];
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        int position;
        double analysed = -1, top = -20;
        long wanted, heard = -10000;
        double retry;
        volatile bool listening, broken;

        public Spectrum(AudioLevel level)
        {
            this.level = level;
            for (int i = 0; i < Size; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1));
            for (int i = 0; i < Size / 2; i++) { cos[i] = Math.Cos(2 * Math.PI * i / Size); sin[i] = -Math.Sin(2 * Math.PI * i / Size); }
        }

        /// <summary>Starts listening on first use and stops by itself soon after the last call.</summary>
        public bool Read(double[] output)
        {
            level.Read();
            double now = clock.Elapsed.TotalSeconds;
            Interlocked.Exchange(ref wanted, clock.ElapsedMilliseconds);
            if (!listening && !broken && level.Pid != 0 && now > retry)
            {
                retry = now + 5;
                listening = true;
                int pid = level.Pid;
                var thread = new Thread(() => Listen(pid)) { IsBackground = true, Name = "Music", Priority = ThreadPriority.BelowNormal };
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
            }
            if (clock.ElapsedMilliseconds - Interlocked.Read(ref heard) > 400) return false;
            if (now - analysed > 0.010) Analyse(now);

            // Spread the bands over however many bars there are.
            for (int i = 0; i < output.Length; i++)
            {
                double from = i * Count / (double)output.Length, to = (i + 1) * Count / (double)output.Length, sum = 0;
                if (to - from <= 1)
                {
                    double at = Math.Min(Count - 1.001, i * (Count - 1) / (double)Math.Max(1, output.Length - 1));
                    sum = bands[(int)at] + (bands[(int)at + 1] - bands[(int)at]) * (at - (int)at);
                }
                else
                {
                    // The average alone looks flat, the peak alone looks nervous.
                    double peak = 0;
                    int n = 0;
                    for (int b = (int)from; b < Math.Min(Count, (int)Math.Ceiling(to)); b++) { sum += bands[b]; peak = Math.Max(peak, bands[b]); n++; }
                    sum = (sum / n + peak) / 2;
                }
                output[i] = sum;
            }
            return true;
        }

        /// <summary>Adds mono samples.</summary>
        public void Push(float[] samples, int count)
        {
            lock (gate)
                for (int i = 0; i < count; i++) { ring[position] = samples[i]; position = (position + 1) % Size; }
            Interlocked.Exchange(ref heard, clock.ElapsedMilliseconds);
        }

        void Analyse(double now)
        {
            double dt = analysed < 0 ? 0.03 : Math.Min(0.2, now - analysed);
            analysed = now;
            lock (gate)
                for (int i = 0; i < Size; i++) { re[i] = ring[(position + i) % Size] * window[i]; im[i] = 0; }
            Transform();

            double loudest = -100;
            double step = Math.Pow(Highest / Lowest, 1.0 / Count);
            for (int b = 0; b < Count; b++)
            {
                double low = Lowest * Math.Pow(step, b) * Size / Rate, high = low * step, power = 0;
                int first = (int)Math.Ceiling(low), last = (int)high;
                if (last < first)
                {
                    int k = (int)low;
                    double part = (low + high) / 2 - k;
                    power = Power(k) * (1 - part) + Power(k + 1) * part;
                }
                for (int k = first; k <= last; k++) power = Math.Max(power, Power(k));
                // Music has less energy the higher it gets. Lift the highs so that every bar gets to move.
                double db = 10 * Math.Log10(power + 1e-12) + 4.3 * Math.Log(low * Rate / Size / 200, 2);
                bands[b] = db;
                loudest = Math.Max(loudest, db);
            }
            // Follow the volume: quiet songs fill the bars as well as loud ones.
            top = loudest > top ? top + (loudest - top) * (1 - Math.Exp(-dt * 12)) : Math.Max(-62, top + (loudest - top) * (1 - Math.Exp(-dt * 0.35)));
            for (int b = 0; b < Count; b++)
            {
                double v = Math.Max(0, Math.Min(1, (bands[b] - top + Range) / Range));
                bands[b] = Math.Pow(v, 1.6);
            }
        }

        double Power(int k) { return (re[k] * re[k] + im[k] * im[k]) / (Size * (double)Size / 16); }

        void Transform()
        {
            for (int i = 1, j = 0; i < Size; i++)
            {
                int bit = Size >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i >= j) continue;
                double t = re[i]; re[i] = re[j]; re[j] = t;
            }
            for (int length = 2; length <= Size; length <<= 1)
            {
                int half = length / 2, stride = Size / length;
                for (int start = 0; start < Size; start += length)
                    for (int k = 0; k < half; k++)
                    {
                        int a = start + k, b = a + half;
                        double c = cos[k * stride], s = sin[k * stride];
                        double x = re[b] * c - im[b] * s, y = re[b] * s + im[b] * c;
                        re[b] = re[a] - x; im[b] = im[a] - y;
                        re[a] += x; im[a] += y;
                    }
            }
        }

        // ---- capture, on its own thread ----

        void Listen(int pid)
        {
            IAudioClient client = null;
            try
            {
                client = Open(pid);
                using (var ready = new AutoResetEvent(false))
                {
                    var format = new WaveFormat { Tag = 1, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 4, Align = 4, Bits = 16 };
                    // LOOPBACK | EVENTCALLBACK | AUTOCONVERTPCM, 200 ms buffer
                    Check(client.Initialize(0, unchecked((int)0x80060000), 2000000, 0, ref format, IntPtr.Zero));
                    Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
                    var id = typeof(IAudioCaptureClient).GUID;
                    object service;
                    Check(client.GetService(ref id, out service));
                    var capture = (IAudioCaptureClient)service;
                    Check(client.Start());
                    var raw = new short[0];
                    var mono = new float[0];
                    // Stop once no bars are visible, or when the player's sound moved to another process.
                    while (clock.ElapsedMilliseconds - Interlocked.Read(ref wanted) < 1500 && level.Pid == pid)
                    {
                        ready.WaitOne(200);
                        int frames;
                        while (capture.GetNextPacketSize(out frames) == 0 && frames > 0)
                        {
                            IntPtr data;
                            int flags;
                            long at, when;
                            Check(capture.GetBuffer(out data, out frames, out flags, out at, out when));
                            if (raw.Length < frames * 2) { raw = new short[frames * 2]; mono = new float[frames]; }
                            bool silent = (flags & 2) != 0;
                            if (!silent) Marshal.Copy(data, raw, 0, frames * 2);
                            for (int i = 0; i < frames; i++) mono[i] = silent ? 0 : (raw[i * 2] + raw[i * 2 + 1]) / 65536f;
                            capture.ReleaseBuffer(frames);
                            Push(mono, frames);
                        }
                    }
                    client.Stop();
                }
            }
            catch (Exception e)
            {
                // Older Windows versions cannot do this. The bars then follow the loudness instead.
                broken = client == null;
                Log.Write("Could not listen to the music app", e);
            }
            finally
            {
                if (client != null) Marshal.ReleaseComObject(client);
                listening = false;
            }
        }

        static void Check(int result) { Marshal.ThrowExceptionForHR(result); }

        static IAudioClient Open(int pid)
        {
            // AUDIOCLIENT_ACTIVATION_PARAMS: process loopback, this process and its children
            IntPtr options = Marshal.AllocHGlobal(12), variant = Marshal.AllocHGlobal(24);
            try
            {
                Marshal.WriteInt32(options, 0, 1);
                Marshal.WriteInt32(options, 4, pid);
                Marshal.WriteInt32(options, 8, 0);
                // PROPVARIANT holding a BLOB
                Marshal.WriteInt64(variant, 0, 65);
                Marshal.WriteInt64(variant, 8, 12);
                Marshal.WriteIntPtr(variant, 16, options);
                var id = typeof(IAudioClient).GUID;
                var done = new Completion();
                IActivateOperation operation;
                Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref id, variant, done, out operation));
                if (!done.Finished.WaitOne(3000)) throw new TimeoutException("Windows did not answer");
                int result;
                object client;
                Check(operation.GetActivateResult(out result, out client));
                Check(result);
                return (IAudioClient)client;
            }
            finally
            {
                Marshal.FreeHGlobal(options);
                Marshal.FreeHGlobal(variant);
            }
        }

        class Completion : ICompletionHandler, IAgileObject
        {
            public readonly ManualResetEvent Finished = new ManualResetEvent(false);
            public int ActivateCompleted(IActivateOperation operation) { Finished.Set(); return 0; }
        }

        [DllImport("Mmdevapi.dll", CharSet = CharSet.Unicode)]
        static extern int ActivateAudioInterfaceAsync(string device, ref Guid id, IntPtr options, ICompletionHandler handler, out IActivateOperation operation);

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short Align, Bits, Extra; }

        [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAgileObject { }

        [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICompletionHandler { [PreserveSig] int ActivateCompleted(IActivateOperation operation); }

        [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IActivateOperation { [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client); }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            [PreserveSig] int Initialize(int share, int flags, long buffer, long period, ref WaveFormat format, IntPtr session);
            void GetBufferSize();
            void GetStreamLatency();
            void GetCurrentPadding();
            void IsFormatSupported();
            void GetMixFormat();
            void GetDevicePeriod();
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long position, out long time);
            [PreserveSig] int ReleaseBuffer(int frames);
            [PreserveSig] int GetNextPacketSize(out int frames);
        }
    }
}
