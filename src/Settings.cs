using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Media;

namespace FragTunes
{
    /// <summary>Everything the user can customize. Bound directly to the settings window.</summary>
    public class Settings : INotifyPropertyChanged
    {
        string style = "Cover", position = "BottomLeft", accent = "auto", background = "Artwork", font = "Bahnschrift";
        double scale = 1, opacity = 1, corners = 12, backgroundStrength = 1, offsetX = 24, offsetY = 96, showSeconds;
        bool showCover = true, showProgress = true, showTime = true, showBars = true, animations = true;
        bool onlyInGame = true, hideWhenPaused = true, ignoreBrowsers;

        public string Style { get { return style; } set { SetText(ref style, value); } }
        public string Position { get { return position; } set { SetText(ref position, value); } }
        public string Accent { get { return accent; } set { SetText(ref accent, value); } }
        public string Background { get { return background; } set { SetText(ref background, value); } }
        public string Font { get { return font; } set { SetText(ref font, value); } }

        public double Scale { get { return scale; } set { SetNumber(ref scale, value, 0.6, 2); } }
        public double Opacity { get { return opacity; } set { SetNumber(ref opacity, value, 0.2, 1); } }
        public double Corners { get { return corners; } set { SetNumber(ref corners, value, 0, 40); } }
        public double BackgroundStrength { get { return backgroundStrength; } set { SetNumber(ref backgroundStrength, value, 0.2, 1); } }
        public double OffsetX { get { return offsetX; } set { SetNumber(ref offsetX, value, 0, 600); } }
        public double OffsetY { get { return offsetY; } set { SetNumber(ref offsetY, value, 0, 600); } }
        /// <summary>Seconds to stay visible after a song change. 0 keeps the overlay up.</summary>
        public double ShowSeconds { get { return showSeconds; } set { SetNumber(ref showSeconds, value, 0, 30); } }

        public bool ShowCover { get { return showCover; } set { SetFlag(ref showCover, value); } }
        public bool ShowProgress { get { return showProgress; } set { SetFlag(ref showProgress, value); } }
        public bool ShowTime { get { return showTime; } set { SetFlag(ref showTime, value); } }
        public bool ShowBars { get { return showBars; } set { SetFlag(ref showBars, value); } }
        public bool Animations { get { return animations; } set { SetFlag(ref animations, value); } }
        public bool OnlyInGame { get { return onlyInGame; } set { SetFlag(ref onlyInGame, value); } }
        public bool HideWhenPaused { get { return hideWhenPaused; } set { SetFlag(ref hideWhenPaused, value); } }
        public bool IgnoreBrowsers { get { return ignoreBrowsers; } set { SetFlag(ref ignoreBrowsers, value); } }

        public event PropertyChangedEventHandler PropertyChanged;

        void Raise(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }

        // A ListBox with nothing selected pushes null back; ignore that.
        void SetText(ref string field, string value, [CallerMemberName] string name = null)
        {
            if (string.IsNullOrWhiteSpace(value) || field == value) return;
            field = value.Trim();
            Raise(name);
        }

        void SetNumber(ref double field, double value, double min, double max, [CallerMemberName] string name = null)
        {
            if (double.IsNaN(value)) return;
            value = Math.Max(min, Math.Min(max, value));
            if (Math.Abs(field - value) < 0.0001) return;
            field = value;
            Raise(name);
        }

        void SetFlag(ref bool field, bool value, [CallerMemberName] string name = null)
        {
            if (field == value) return;
            field = value;
            Raise(name);
        }

        /// <summary>Returns null for "auto" or anything that is not a color.</summary>
        public Color? CustomAccent()
        {
            if (accent == "auto") return null;
            try { return (Color)ColorConverter.ConvertFromString(accent); }
            catch (FormatException) { return null; }
        }

        public void CopyFrom(Settings other)
        {
            foreach (var p in typeof(Settings).GetProperties()) p.SetValue(this, p.GetValue(other, null), null);
        }

        public static Settings Load(string path)
        {
            var result = new Settings();
            if (!File.Exists(path)) return result;
            try
            {
                var saved = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                foreach (var p in typeof(Settings).GetProperties())
                {
                    object value;
                    if (saved == null || !saved.TryGetValue(p.Name, out value) || value == null) continue;
                    try
                    {
                        p.SetValue(result, Convert.ChangeType(value, p.PropertyType,
                            System.Globalization.CultureInfo.InvariantCulture), null);
                    }
                    catch (Exception e) { Log.Write("Ignored setting " + p.Name, e); }
                }
            }
            catch (Exception e) { Log.Write("Could not read settings, using defaults", e); }
            return result;
        }

        public void Save(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                var json = new StringBuilder("{\r\n");
                var serializer = new JavaScriptSerializer();
                var props = typeof(Settings).GetProperties();
                for (int i = 0; i < props.Length; i++)
                    json.Append("  \"" + props[i].Name + "\": " + serializer.Serialize(props[i].GetValue(this, null))
                        + (i < props.Length - 1 ? ",\r\n" : "\r\n"));
                File.WriteAllText(path, json.Append("}\r\n").ToString());
            }
            catch (Exception e) { Log.Write("Could not save settings", e); }
        }
    }

    static class Log
    {
        public static string Path;
        static string last;

        public static void Write(string what, Exception e)
        {
            string message = what + ": " + e.GetType().Name + ": " + e.Message;
            if (message == last || Path == null) return;
            last = message;
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
                File.AppendAllText(Path, DateTime.Now.ToString("s") + " " + message + "\r\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
