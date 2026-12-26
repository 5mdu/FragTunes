using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace FragTunes
{
    public class Track
    {
        public string Title, Artist, AppId;
        public Artwork Art;
        public bool Playing;
        public TimeSpan Position, Length;
        public DateTime Stamp;

        public string Key { get { return Title + "\n" + Artist; } }

        /// <summary>Players only report their position now and then, so fill in the time since.</summary>
        public TimeSpan CurrentPosition()
        {
            var now = Playing ? Position + (DateTime.UtcNow - Stamp) : Position;
            if (now < TimeSpan.Zero) return TimeSpan.Zero;
            return now > Length ? Length : now;
        }

        public static Track Demo()
        {
            return new Track
            {
                Title = "Midnight Rotation", Artist = "The Eco Rounds", Art = Artwork.Demo(), Playing = true,
                Position = TimeSpan.FromSeconds(83), Length = TimeSpan.FromSeconds(214), Stamp = DateTime.UtcNow
            };
        }
    }

    static class AsyncOperationExtensions
    {
        /// <summary>
        /// Awaits a Windows operation. .NET has its own version of this, but it cannot be used
        /// with the compiler that ships with Windows.
        /// </summary>
        public static Task<T> ToTask<T>(this IAsyncOperation<T> operation)
        {
            var source = new TaskCompletionSource<T>();
            operation.Completed = (op, status) =>
            {
                if (status == AsyncStatus.Completed)
                {
                    try { source.TrySetResult(op.GetResults()); }
                    catch (Exception e) { source.TrySetException(e); }
                }
                else if (status == AsyncStatus.Canceled) source.TrySetCanceled();
                else source.TrySetException(op.ErrorCode ?? new IOException("Windows media request failed"));
            };
            return source.Task;
        }
    }

    /// <summary>Reads the current song from Windows' own media controls.</summary>
    class MediaReader
    {
        const int ArtRetries = 6; // artwork often arrives a little after the title
        static readonly string[] Browsers = { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "308046B0AF4A39CB" };

        GlobalSystemMediaTransportControlsSessionManager manager;
        GlobalSystemMediaTransportControlsSession active;
        string artKey;
        int artTries;
        byte[] artBytes;
        Artwork art;

        public async Task<Track> Read(bool ignoreBrowsers)
        {
            if (manager == null) manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().ToTask();

            var sessions = new List<GlobalSystemMediaTransportControlsSession>();
            var current = manager.GetCurrentSession();
            if (current != null) sessions.Add(current);
            sessions.AddRange(manager.GetSessions());

            Track paused = null;
            GlobalSystemMediaTransportControlsSession pausedSession = null;
            foreach (var session in sessions)
            {
                if (ignoreBrowsers && IsBrowser(session.SourceAppUserModelId)) continue;
                var info = session.GetPlaybackInfo();
                if (info == null) continue;
                bool playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                bool isPaused = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;
                if (!playing && (!isPaused || paused != null)) continue;

                var track = await ReadTrack(session, playing);
                if (track == null) continue;
                if (playing) { active = session; return track; }
                paused = track;
                pausedSession = session;
            }
            active = pausedSession;
            return paused;
        }

        public enum Command { Previous, PlayPause, Next }

        /// <summary>Sends a media key style command to the player that is being shown.</summary>
        public async Task Send(Command command)
        {
            var session = active;
            if (session == null) return;
            if (command == Command.Previous) await session.TrySkipPreviousAsync().ToTask();
            else if (command == Command.Next) await session.TrySkipNextAsync().ToTask();
            else await session.TryTogglePlayPauseAsync().ToTask();
        }

        static bool IsBrowser(string id)
        {
            return id != null && Browsers.Any(b => id.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        async Task<Track> ReadTrack(GlobalSystemMediaTransportControlsSession session, bool playing)
        {
            var media = await session.TryGetMediaPropertiesAsync().ToTask();
            if (media == null || string.IsNullOrEmpty(media.Title)) return null;

            var track = new Track { Title = media.Title, Artist = media.Artist ?? "", AppId = session.SourceAppUserModelId, Playing = playing, Stamp = DateTime.UtcNow };
            var time = session.GetTimelineProperties();
            if (time != null)
            {
                track.Length = time.EndTime - time.StartTime;
                track.Position = time.Position - time.StartTime;
                // Some players never set this, which leaves it in the year 1601.
                if (time.LastUpdatedTime.Year > 2000) track.Stamp = time.LastUpdatedTime.UtcDateTime;
            }

            if (track.Key != artKey)
            {
                artKey = track.Key;
                artTries = ArtRetries;
                artBytes = null;
                art = null;
            }
            if (artTries > 0)
            {
                artTries--;
                try
                {
                    var bytes = await ReadThumbnail(media.Thumbnail);
                    if (bytes != null && (artBytes == null || !bytes.SequenceEqual(artBytes)))
                    {
                        art = Artwork.FromBytes(bytes);
                        artBytes = bytes;
                    }
                }
                catch (Exception e) { Log.Write("Could not read album art", e); }
            }
            track.Art = art;
            return track;
        }

        static async Task<byte[]> ReadThumbnail(IRandomAccessStreamReference reference)
        {
            if (reference == null) return null;
            using (var source = await reference.OpenReadAsync().ToTask())
            using (var reader = new DataReader(source))
            {
                if (source.Size == 0 || source.Size > 20 * 1024 * 1024) return null;
                var bytes = new byte[await reader.LoadAsync((uint)source.Size).ToTask()];
                reader.ReadBytes(bytes);
                return bytes;
            }
        }
    }
}
