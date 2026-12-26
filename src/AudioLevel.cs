using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FragTunes
{
    /// <summary>
    /// How loud the music app is right now, from the same meters the Windows volume mixer shows.
    /// Only the player's own sound counts, so gunshots do not move the bars.
    /// </summary>
    class AudioLevel
    {
        readonly List<IAudioMeterInformation> meters = new List<IAudioMeterInformation>();
        readonly List<int> owners = new List<int>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        string app;
        double nextSearch, lastRead = -1, low, high, value = -1, lastSound;

        public void Follow(string appId)
        {
            if (appId == app) return;
            app = appId;
            Pid = 0;
            meters.Clear();
            nextSearch = 0;
            value = -1;
        }

        /// <summary>The process that is making the sound, or 0.</summary>
        public int Pid { get; private set; }

        /// <summary>0 to 1, or -1 when the player's meter is not available.</summary>
        public double Read()
        {
            double now = clock.Elapsed.TotalSeconds;
            if (now - lastRead < 0.008) return value;
            double dt = Math.Min(0.1, now - lastRead);
            lastRead = now;

            if (now >= nextSearch && (meters.Count == 0 || now - lastSound > 3))
            {
                nextSearch = now + 3;
                try { Search(); }
                catch (Exception e) { meters.Clear(); Log.Write("Audio meter not available", e); }
            }

            double peak = 0;
            for (int i = 0; i < meters.Count; i++)
            {
                float p;
                if (meters[i].GetPeakValue(out p) != 0 || p <= peak) continue;
                peak = p;
                Pid = owners[i];
            }
            if (peak > 0.001) lastSound = now;
            if (meters.Count == 0 || now - lastSound > 1.5) return value = -1;

            // Place the level between the quietest and loudest recent moments, so any volume looks lively.
            high = peak > high ? peak : high + (peak - high) * (1 - Math.Exp(-dt * 0.5));
            low = peak < low ? peak : low + (peak - low) * (1 - Math.Exp(-dt * 0.5));
            return value = Math.Max(0, Math.Min(1, (peak - low) / Math.Max(high - low, 0.2 * high + 0.0001)));
        }

        void Search()
        {
            meters.Clear();
            owners.Clear();
            if (string.IsNullOrEmpty(app)) return;
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice device;
            if (devices.GetDefaultAudioEndpoint(0, 1, out device) != 0) return;
            var id = typeof(IAudioSessionManager2).GUID;
            object manager;
            if (device.Activate(ref id, 23, IntPtr.Zero, out manager) != 0) return;
            IAudioSessionEnumerator sessions;
            if (((IAudioSessionManager2)manager).GetSessionEnumerator(out sessions) != 0) return;
            int count;
            sessions.GetCount(out count);
            for (int i = 0; i < count; i++)
            {
                object session;
                uint pid;
                if (sessions.GetSession(i, out session) != 0) continue;
                var control = session as IAudioSessionControl2;
                if (control == null || control.GetProcessId(out pid) != 0 || pid == 0) continue;
                try
                {
                    using (var process = Process.GetProcessById((int)pid))
                    {
                        string name = process.ProcessName;
                        if (name.Length < 3 || app.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    }
                }
                catch (ArgumentException) { continue; }
                catch (InvalidOperationException) { continue; }
                var meter = session as IAudioMeterInformation;
                if (meter == null) continue;
                meters.Add(meter);
                owners.Add((int)pid);
            }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints();
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            void GetAudioSessionControl();
            void GetSimpleAudioVolume();
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
        }

        // Unused methods are only here to keep the ones we call at the right position.
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            void GetState();
            void GetDisplayName();
            void SetDisplayName();
            void GetIconPath();
            void SetIconPath();
            void GetGroupingParam();
            void SetGroupingParam();
            void RegisterAudioSessionNotification();
            void UnregisterAudioSessionNotification();
            void GetSessionIdentifier();
            void GetSessionInstanceIdentifier();
            [PreserveSig] int GetProcessId(out uint pid);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }
    }
}
