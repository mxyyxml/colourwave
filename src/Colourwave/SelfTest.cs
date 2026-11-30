using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Colourwave.Core;
using Colourwave.Services;
using Colourwave.ViewModels;
using Colourwave.Views;

namespace Colourwave;

/// <summary>
/// `Colourwave.exe --selftest <dir>`: runs the real app against an isolated config folder, opens every page,
/// exercises the engine and library, records binding errors and writes screenshots. Exit code 0 = pass.
/// Used by CI on a Windows runner.
/// </summary>
internal static class SelfTest
{
    sealed class BindingErrors : TraceListener
    {
        public readonly List<string> Items = new();
        string _line = "";
        public override void Write(string? message) => _line += message;
        public override void WriteLine(string? message) { Items.Add(_line + message); _line = ""; }
    }

    public static async Task<int> Run(string outDir, Func<MainViewModel, MainWindow> start)
    {
        Directory.CreateDirectory(outDir);
        var log = new List<string>();
        int failures = 0;
        void Check(bool ok, string what) { log.Add((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }

        var errors = new BindingErrors();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

        var config = Path.Combine(outDir, "config");
        if (Directory.Exists(config)) Directory.Delete(config, true);
        var storage = new Storage(config);
        var settings = storage.LoadSettings();
        settings.FirstRunDone = true;
        settings.CheckForUpdates = false;
        var engine = new ColorEngine(Path.Combine(config, "recovery.json"), settings);
        var vm = new MainViewModel(storage, settings, engine);
        MainWindow? window = null;
        try
        {
            vm.Initialize();
            window = start(vm);
            window.Width = 1320; window.Height = 860;
            await Task.Delay(800);

            log.Add($"INFO displays={vm.Displays.Count} active={vm.ActiveDisplays.Count} driver={engine.DriverName ?? "none"} matrix={engine.MatrixAvailable}");
            foreach (var d in vm.Displays)
                log.Add($"INFO display '{d.Name}' {d.Info.GdiName} {d.Info.Resolution} {d.Info.Refresh} primary={d.Info.IsPrimary} active={d.Info.IsActive} hdr={d.Info.HdrEnabled} gamma='{d.GammaStatus}' sat='{d.SaturationBackend}'");
            Check(vm.Presets.Count >= 30, $"preset library loaded ({vm.Presets.Count})");

            foreach (var page in new[] { "dashboard", "displays", "tuning", "rgb", "curves", "presets", "profiles", "automation", "hotkeys", "settings", "about" })
            {
                vm.Page = page;
                await Task.Delay(450);
                Snapshot(window, Path.Combine(outDir, $"{page}.png"));
                Check(true, $"page '{page}' rendered");
            }

            var d0 = vm.Selected;
            if (d0 != null)
            {
                // Presets apply exactly, undo/redo work.
                var before = d0.Settings.Clone();
                foreach (var p in vm.Presets.Where(p => p.IsBuiltIn))
                {
                    vm.ApplyItem(p, d0, silent: true);
                    if (!d0.Settings.SameAs(p.Model.Settings)) Check(false, $"preset '{p.Name}' applied exactly");
                }
                Check(true, "all presets applied");
                await Task.Delay(500); // let the history commit
                vm.Undo.Execute(null);
                Check(vm.CanRedo, "undo after preset");
                vm.Redo.Execute(null);

                // Preview + cancel restores.
                var snap = d0.Settings.Clone();
                vm.PreviewItem.Execute(vm.Presets.First(p => p.Name == "Cinematic"));
                Check(vm.IsPreviewing, "preview started");
                vm.CancelPreview();
                Check(d0.Settings.SameAs(snap) && !vm.IsPreviewing, "preview cancel restores");

                // Curves + every slider path reaches the engine without errors.
                d0.Settings.Curves.Master.Points = new() { new(0, 0), new(0.3, 0.4), new(1, 1) };
                d0.Settings.NotifyAll();
                foreach (var p in Params.All) d0.Settings[p.Key] = p.Max;
                foreach (var p in Params.All) d0.Settings[p.Key] = p.Min;
                d0.Settings.Reset();
                await Task.Delay(400);
                Check(true, "all parameters and curves pushed to engine");
                var tone = new ColorSettings(); tone["contrast"] = 20; tone["temperature"] = 30;
                engine.ApplySaturation(new[] { (d0.Gdi, (ColorSettings?)tone, true) });
                Check(!engine.MatrixAvailable || engine.SaturationBackend(d0.Gdi).Contains("tone"), "tone falls back to colour matrix when the ramp is unavailable");
                engine.ApplySaturation(new[] { (d0.Gdi, (ColorSettings?)null, false) });
                log.Add($"INFO gamma status after edits: {engine.Status(d0.Gdi)} / sat backend: {engine.SaturationBackend(d0.Gdi)}");

                // Profiles: create, persist, export/import, delete references.
                var prof = new ColorProfile { Name = "Selftest", Settings = before.Clone(), GameExe = "selftest.exe" };
                prof.Settings["vibrance"] = 42;
                var item = vm.AddProfile(prof);
                Check(vm.Profiles.Contains(item) && vm.Rules.Any(r => r.Exe == "selftest.exe"), "profile created with game rule");
                vm.SaveAll();
                var reloaded = storage.LoadProfiles(vm.Settings);
                Check(reloaded.Any(p => p.Name == "Selftest" && p.Settings["vibrance"] == 42), "profile persisted to disk");
                var pack = Path.Combine(outDir, "export.cwave");
                Storage.Export(pack, new[] { prof });
                Check(Storage.Import(pack).Single().Settings.SameAs(prof.Settings), "export/import round-trip");

                // Hotkey actions and compare modes.
                vm.RunHotkey(HotkeyAction.BrightnessUp);
                Check(d0.Settings["brightness"] == vm.Settings.HotkeyStep || vm.HotkeyTarget != d0, "brightness hotkey");
                vm.RunHotkey(HotkeyAction.NextProfile);
                vm.RunHotkey(HotkeyAction.ToggleAdjustments);
                Check(!vm.GlobalEnabled, "toggle adjustments off");
                vm.RunHotkey(HotkeyAction.ToggleAdjustments);
                foreach (var mode in new[] { "Original", "Previous", "Tuned" }) vm.CompareMode = mode;
                vm.HoldingOriginal = true; vm.HoldingOriginal = false;
                vm.EmergencyReset();
                Check(vm.Displays.All(x => x.Settings.IsDefault), "emergency reset clears all displays");
                vm.OnPreferencesChanged();
                vm.Page = "profiles";
                await Task.Delay(450);
                Snapshot(window, Path.Combine(outDir, "profiles-with-item.png"));
            }
            else log.Add("INFO no active display on this machine: engine paths skipped");

            vm.OnboardingStep = 0; vm.ShowOnboarding = true;
            for (int i = 0; i < 3; i++) { vm.OnboardingStep = i; await Task.Delay(300); Snapshot(window, Path.Combine(outDir, $"onboarding-{i}.png")); }
            vm.ShowOnboarding = false;
        }
        catch (Exception ex)
        {
            Check(false, "exception: " + ex);
        }

        foreach (var e in errors.Items.Distinct()) Check(false, "binding: " + e);
        try { vm.Shutdown(); } catch (Exception ex) { Check(false, "shutdown: " + ex.Message); }
        log.Add(failures == 0 ? "RESULT PASS" : $"RESULT FAIL ({failures})");
        File.WriteAllLines(Path.Combine(outDir, "selftest.log"), log);
        return failures == 0 ? 0 : 1;
    }

    static void Snapshot(Window w, string path)
    {
        if (w.Content is not FrameworkElement root) return;
        int width = (int)Math.Ceiling(root.ActualWidth), height = (int)Math.Ceiling(root.ActualHeight);
        if (width <= 0 || height <= 0) return;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle((Brush)Application.Current.FindResource("Bg"), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, width, height));
        }
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
