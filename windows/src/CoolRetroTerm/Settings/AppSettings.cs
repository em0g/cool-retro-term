// The settings of the application: the profile in use, the general settings, and the
// profiles the user has saved, kept in a JSON file. Values derived from them are
// computed as upstream's ApplicationSettings.qml does.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoolRetroTerm.Settings
{
    internal sealed class ProfileItem
    {
        public string Name;
        public string Json;
        public bool Builtin;
        public override string ToString() => Name;
    }

    /// <summary>The settings as one consistent copy, for the thread that draws.</summary>
    internal sealed class SettingsSnapshot
    {
        public Profile Profile;
        public int EffectsFrameSkip;
        public double WindowScaling;
        public double FontScaling;
        public double BloomQuality;
        public double BurnInQuality;
        public bool ShowTerminalSize;
        public long Version;

        // derived values, as ApplicationSettings.qml has them
        public const double ScreenCurvatureSize = 0.6;
        public const double BaseFontScaling = 0.75;
        public const double MinBurnInFadeTime = 0.16;
        public const double MaxBurnInFadeTime = 1.6;

        public double TotalFontScaling => BaseFontScaling * FontScaling;
        public double FrameShininess => Profile.FrameShininess * 0.5;
        public double FrameSize => Profile.FrameSize * 0.05;
        public double ScreenRadius => Lint(4.0, 120.0, Profile.ScreenRadius);
        public double Margin => Lint(1.0, 40.0, Profile.Margin) + (1.0 - Math.Sqrt(0.5)) * ScreenRadius;
        public bool FrameEnabled => Profile.AmbientLight > 0 || Profile.FrameSize > 0 || Profile.ScreenCurvature > 0;

        Rgb Saturated => Rgb.Mix(Rgb.Parse(Profile.FontColor), new Rgb(1, 1, 1), Profile.SaturationColor * 0.5);
        public Rgb FontColor => Rgb.Mix(Rgb.Parse(Profile.BackgroundColor), Saturated, 0.7 + Profile.Contrast * 0.3);
        public Rgb BackgroundColor => Rgb.Mix(Saturated, Rgb.Parse(Profile.BackgroundColor), 0.7 + Profile.Contrast * 0.3);
        public Rgb FrameColor => Rgb.Parse(Profile.FrameColor);

        public static double Lint(double a, double b, double t) => (1 - t) * a + t * b;
    }

    internal sealed class AppSettings
    {
        public static readonly AppSettings Current = new AppSettings();

        public const double MinimumFontScaling = 0.25;
        public const double MaximumFontScaling = 2.50;

        readonly object gate = new object();
        Profile profile = BuiltinDefault();
        long version = 1;

        // general settings
        public int EffectsFrameSkip = 3;
        public double WindowScaling = 1.0;
        public bool ShowTerminalSize = true;
        public double FontScaling = 1.0;
        public double BloomQuality = 0.5;
        public double BurnInQuality = 0.5;
        public bool UseCustomCommand = false;
        public string CustomCommand = "";

        public readonly List<ProfileItem> Profiles = new List<ProfileItem>();

        /// <summary>Something changed; the windows redraw with the new settings.</summary>
        public event Action Changed;

        public static string FilePath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "cool-retro-term", "settings.json");

        AppSettings()
        {
            foreach (var (name, json) in BuiltinProfiles.All)
                Profiles.Add(new ProfileItem { Name = name, Json = json, Builtin = true });
        }

        static Profile BuiltinDefault() => Profile.Parse(BuiltinProfiles.All[0].Json);

        /// <summary>The profile in use. Change it through <see cref="Update"/>.</summary>
        public Profile Profile { get { lock (gate) return profile.Clone(); } }

        public void Update(Action<Profile> change)
        {
            lock (gate)
            {
                change(profile);
                version++;
            }
            Changed?.Invoke();
        }

        public void UpdateGeneral(Action<AppSettings> change)
        {
            lock (gate)
            {
                change(this);
                version++;
            }
            Changed?.Invoke();
        }

        public void LoadProfile(string json)
        {
            Update(p => p.Load(JsonNode.Parse(json) as JsonObject));
        }

        public void ZoomIn() => UpdateGeneral(s => s.FontScaling = Math.Min(Math.Round(s.FontScaling + 0.05, 2), MaximumFontScaling));
        public void ZoomOut() => UpdateGeneral(s => s.FontScaling = Math.Max(Math.Round(s.FontScaling - 0.05, 2), MinimumFontScaling));

        public SettingsSnapshot Snapshot()
        {
            lock (gate)
            {
                return new SettingsSnapshot
                {
                    Profile = profile.Clone(),
                    EffectsFrameSkip = Math.Max(1, EffectsFrameSkip),
                    WindowScaling = Math.Clamp(WindowScaling, 0.25, 1.0),
                    FontScaling = Math.Clamp(FontScaling, MinimumFontScaling, MaximumFontScaling),
                    BloomQuality = Math.Clamp(BloomQuality, 0.25, 1.0),
                    BurnInQuality = Math.Clamp(BurnInQuality, 0.25, 1.0),
                    ShowTerminalSize = ShowTerminalSize,
                    Version = version,
                };
            }
        }

        public long Version { get { lock (gate) return version; } }

        // ------------------------------------------------------------------ the file

        public void Load(bool defaults)
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var root = JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject;
                    // --default-settings leaves out the settings but keeps the custom profiles, as upstream does
                    if (defaults) root?.Remove("settings");
                    if (defaults) root?.Remove("profile");
                    if (root?["settings"] is JsonObject s)
                    {
                        EffectsFrameSkip = (int)Profile.Num(s, "effectsFrameSkip", EffectsFrameSkip);
                        WindowScaling = Profile.Num(s, "windowScaling", WindowScaling);
                        ShowTerminalSize = Profile.Bool(s, "showTerminalSize", ShowTerminalSize);
                        FontScaling = Profile.Num(s, "fontScaling", FontScaling);
                        BloomQuality = Profile.Num(s, "bloomQuality", BloomQuality);
                        BurnInQuality = Profile.Num(s, "burnInQuality", BurnInQuality);
                        UseCustomCommand = Profile.Bool(s, "useCustomCommand", UseCustomCommand);
                        CustomCommand = Profile.Str(s, "customCommand", CustomCommand);
                    }
                    if (root?["profile"] is JsonObject p) profile.Load(p);
                    if (root?["customProfiles"] is JsonArray list)
                    {
                        foreach (var item in list)
                        {
                            if (item is not JsonObject o) continue;
                            string name = Profile.Str(o, "text", null);
                            string json = Profile.Str(o, "obj_string", null);
                            if (name != null && json != null) Profiles.Add(new ProfileItem { Name = name, Json = json, Builtin = false });
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Log.Write("Could not read the settings: " + e.Message);
            }
            version++;
        }

        public void Save()
        {
            try
            {
                JsonObject root;
                lock (gate)
                {
                    var custom = new JsonArray();
                    foreach (var p in Profiles)
                        if (!p.Builtin) custom.Add(new JsonObject { ["text"] = p.Name, ["obj_string"] = p.Json, ["builtin"] = false });
                    root = new JsonObject
                    {
                        ["settings"] = new JsonObject
                        {
                            ["effectsFrameSkip"] = EffectsFrameSkip,
                            ["windowScaling"] = WindowScaling,
                            ["showTerminalSize"] = ShowTerminalSize,
                            ["fontScaling"] = FontScaling,
                            ["bloomQuality"] = BloomQuality,
                            ["burnInQuality"] = BurnInQuality,
                            ["useCustomCommand"] = UseCustomCommand,
                            ["customCommand"] = CustomCommand,
                        },
                        ["profile"] = profile.ToJson(),
                        ["customProfiles"] = custom,
                    };
                }
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception e)
            {
                Log.Write("Could not save the settings: " + e.Message);
            }
        }

        public void NotifyProfilesChanged() => Changed?.Invoke();
    }
}
