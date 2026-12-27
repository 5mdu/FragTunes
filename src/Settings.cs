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
        string style = "Cover", position = "BottomLeft", accent = "auto", background = "Artwork", font = "Segoe UI Variable Display";
        string motion = "Balanced", showIn = "Games", showWhen = "Always", extraGames = "none", theme = "Midnight";
        string crosshairShape = "Cross", crosshairColor = "#5CFF7A", crosshairImage = "none", crosshairPro = "none";
        double scale = 1, opacity = 1, corners = 16, backgroundStrength = 1, offsetX = 24, offsetY = 96, showSeconds = 6;
        double customX = 0.02, customY = 0.85;
        double crosshairLength = 8, crosshairThickness = 2, crosshairGap = 4, crosshairOpacity = 1;
        double crosshairHeight, crosshairStretch = 4 / 3.0, crosshairOutlineOpacity = 1;
        bool showCover = true, showProgress = true, showTime = true, showBars = true, animations = true;
        bool hideWhenPaused = true, ignoreBrowsers, welcomed, overlayOn = true, canDrag;
        bool shine = true, shortcuts;
        bool crosshairOn, crosshairDot, crosshairOutline = true, crosshairHalfOutline, crosshairStretched;

        /// <summary>Colors of the app itself. The overlay has its own: Accent and Background.</summary>
        public string Theme { get { return theme; } set { SetText(ref theme, value); } }
        public string Style { get { return style; } set { SetText(ref style, value); } }
        /// <summary>One of nine spots such as BottomLeft, or Custom after dragging.</summary>
        public string Position { get { return position; } set { SetText(ref position, value); } }
        public string Accent { get { return accent; } set { SetText(ref accent, value); } }
        public string Background { get { return background; } set { SetText(ref background, value); } }
        public string Font { get { return font; } set { SetText(ref font, value); } }
        /// <summary>Light, Balanced or Smooth: how much the overlay moves while you play.</summary>
        public string Motion { get { return motion; } set { SetText(ref motion, value); } }
        /// <summary>Games, CS2 or Everywhere.</summary>
        public string ShowIn { get { return showIn; } set { SetText(ref showIn, value); } }
        /// <summary>Always, or Change to pop up for a few seconds on a new song.</summary>
        public string ShowWhen { get { return showWhen; } set { SetText(ref showWhen, value); } }
        /// <summary>Extra process names that count as games, separated by commas.</summary>
        public string ExtraGames { get { return extraGames; } set { SetText(ref extraGames, string.IsNullOrWhiteSpace(value) ? "none" : value); } }

        public double Scale { get { return scale; } set { SetNumber(ref scale, value, 0.6, 2); } }
        public double Opacity { get { return opacity; } set { SetNumber(ref opacity, value, 0.2, 1); } }
        public double Corners { get { return corners; } set { SetNumber(ref corners, value, 0, 40); } }
        public double BackgroundStrength { get { return backgroundStrength; } set { SetNumber(ref backgroundStrength, value, 0.2, 1); } }
        public double OffsetX { get { return offsetX; } set { SetNumber(ref offsetX, value, 0, 600); } }
        public double OffsetY { get { return offsetY; } set { SetNumber(ref offsetY, value, 0, 600); } }
        /// <summary>Custom position, as a share of the free space around the overlay.</summary>
        public double CustomX { get { return customX; } set { SetNumber(ref customX, value, 0, 1); } }
        public double CustomY { get { return customY; } set { SetNumber(ref customY, value, 0, 1); } }
        public double ShowSeconds { get { return showSeconds; } set { SetNumber(ref showSeconds, value, 3, 60); } }

        public bool ShowCover { get { return showCover; } set { SetFlag(ref showCover, value); } }
        public bool ShowProgress { get { return showProgress; } set { SetFlag(ref showProgress, value); } }
        public bool ShowTime { get { return showTime; } set { SetFlag(ref showTime, value); } }
        public bool ShowBars { get { return showBars; } set { SetFlag(ref showBars, value); } }
        public bool Animations { get { return animations; } set { SetFlag(ref animations, value); } }
        /// <summary>A streak of light when a new song starts.</summary>
        public bool Shine { get { return shine; } set { SetFlag(ref shine, value); } }
        /// <summary>Ctrl + Alt + F9 to F12, see <see cref="Hotkeys"/>.</summary>
        public bool Shortcuts { get { return shortcuts; } set { SetFlag(ref shortcuts, value); } }
        public bool HideWhenPaused { get { return hideWhenPaused; } set { SetFlag(ref hideWhenPaused, value); } }
        public bool IgnoreBrowsers { get { return ignoreBrowsers; } set { SetFlag(ref ignoreBrowsers, value); } }
        public bool Welcomed { get { return welcomed; } set { SetFlag(ref welcomed, value); } }

        public bool OverlayOn { get { return overlayOn; } set { SetFlag(ref overlayOn, value); } }
        /// <summary>Unlocks the overlay so the mouse can move it. Always starts locked.</summary>
        public bool CanDrag { get { return canDrag; } set { SetFlag(ref canDrag, value); } }

        public bool CrosshairOn { get { return crosshairOn; } set { SetFlag(ref crosshairOn, value); } }
        /// <summary>Cross, T, X, Circle, Chevron, Brackets, Diamond or Dot.</summary>
        public string CrosshairShape { get { return crosshairShape; } set { SetText(ref crosshairShape, value); } }
        public string CrosshairColor { get { return crosshairColor; } set { SetText(ref crosshairColor, value); } }
        /// <summary>Name of the pro whose crosshair was picked last, or none.</summary>
        public string CrosshairPro { get { return crosshairPro; } set { SetText(ref crosshairPro, value); } }
        /// <summary>Path of a picture to use instead of a drawn crosshair, or none.</summary>
        public string CrosshairImage { get { return crosshairImage; } set { SetText(ref crosshairImage, value); } }
        public double CrosshairLength { get { return crosshairLength; } set { SetNumber(ref crosshairLength, Math.Round(value), 1, 40); } }
        public double CrosshairThickness { get { return crosshairThickness; } set { SetNumber(ref crosshairThickness, Math.Round(value), 1, 12); } }
        public double CrosshairGap { get { return crosshairGap; } set { SetNumber(ref crosshairGap, Math.Round(value), -4, 30); } }
        /// <summary>Screen height the sizes were made for, or 0 to use them as real pixels.</summary>
        public double CrosshairHeight { get { return crosshairHeight; } set { SetNumber(ref crosshairHeight, value, 0, 4320); } }
        /// <summary>How much wider a stretched picture makes it. Only used while CrosshairStretched is on.</summary>
        public double CrosshairStretch { get { return crosshairStretch; } set { SetNumber(ref crosshairStretch, value, 1, 1.5); } }
        public double CrosshairOpacity { get { return crosshairOpacity; } set { SetNumber(ref crosshairOpacity, value, 0.2, 1); } }
        public bool CrosshairDot { get { return crosshairDot; } set { SetFlag(ref crosshairDot, value); } }
        public bool CrosshairOutline { get { return crosshairOutline; } set { SetFlag(ref crosshairOutline, value); } }
        public bool CrosshairStretched { get { return crosshairStretched; } set { SetFlag(ref crosshairStretched, value); } }
        public bool CrosshairHalfOutline { get { return crosshairHalfOutline; } set { SetFlag(ref crosshairHalfOutline, value); } }
        public double CrosshairOutlineOpacity { get { return crosshairOutlineOpacity; } set { SetNumber(ref crosshairOutlineOpacity, value, 0, 1); } }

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

        /// <summary>Raised after the settings reached the disk.</summary>
        public event Action Saved;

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
                    if (p.Name == "CanDrag") continue;
                    if (saved == null || !saved.TryGetValue(p.Name, out value) || value == null) continue;
                    // Before 1.3, zero seconds meant "always". That is now a choice of its own.
                    if (p.Name == "ShowSeconds" && value.ToString() == "0") continue;
                    try
                    {
                        p.SetValue(result, Convert.ChangeType(value, p.PropertyType,
                            System.Globalization.CultureInfo.InvariantCulture), null);
                    }
                    catch (Exception e) { Log.Write("Ignored setting " + p.Name, e); }
                }
                // 1.3 hid the overlay between songs unless told otherwise. It now stays on by default.
                if (saved != null && !saved.ContainsKey("OverlayOn")) result.ShowWhen = "Always";
                if (saved != null && !saved.ContainsKey("CrosshairHeight")) ProCrosshair.Upgrade(result);
                if (saved != null && !saved.ContainsKey("CrosshairStretched") && ProCrosshair.Picked(result) == null) result.CrosshairStretch = 4 / 3.0;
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
                // Write a new file first, so a crash or power cut can never leave half a file behind.
                string fresh = path + ".new";
                File.WriteAllText(fresh, json.Append("}\r\n").ToString());
                if (!File.Exists(path)) File.Move(fresh, path);
                else
                {
                    try { File.Replace(fresh, path, null); }
                    catch (IOException)
                    {
                        // Something is reading the file right now, such as a backup or virus scanner.
                        File.Copy(fresh, path, true);
                        File.Delete(fresh);
                    }
                }
                var saved = Saved;
                if (saved != null) saved();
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
