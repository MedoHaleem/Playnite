using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite;
using Playnite.SDK;

// Writes down what every application resource resolves to, so that runs with and without the index can be compared.
// usage: PlayniteBench.exe run resources <workDir> <out.txt> <desktop|fullscreen> <theme folder or -> [index]
static class ResourceCheck
{
    public static void Run(string outFile, string mode, string themeDir, bool index)
    {
        var bin = AppDomain.CurrentDomain.BaseDirectory; var fullscreen = mode == "fullscreen";
        var asm = Assembly.LoadFrom(Path.Combine(bin, fullscreen ? "Playnite.FullscreenApp.exe" : "Playnite.DesktopApp.exe"));
        AppBench.SetResourceAssembly(asm);
        var app = (Application)Activator.CreateInstance(asm.GetType(fullscreen ? "Playnite.FullscreenApp.App" : "Playnite.DesktopApp.App"));
        typeof(PlayniteApplication).GetProperty("CurrentNative", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, app);
        var appMode = fullscreen ? ApplicationMode.Fullscreen : ApplicationMode.Desktop;
        var def = new ThemeManifest { DirectoryName = "Default", DirectoryPath = Path.Combine(PlaynitePaths.ThemesProgramPath, ThemeManager.GetThemeRootDir(appMode), "Default"), Name = "Default", Id = fullscreen ? ThemeManager.DefaultFullscreenThemeId : ThemeManager.DefaultDesktopThemeId };
        ThemeManager.SetDefaultTheme(def);
        app.GetType().GetMethod("InitializeComponent").Invoke(app, null);
        using (var w = new StreamWriter(outFile))
        {
            if (themeDir != "-")
            {
                var theme = new ThemeManifest(Path.Combine(themeDir, "theme.yaml"));
                ThemeManager.SetCurrentTheme(theme);
                w.WriteLine("theme: " + ThemeManager.ApplyTheme(app, theme, appMode));
            }
            var keys = Keys(app.Resources).Distinct().OrderBy(a => a.ToString(), StringComparer.Ordinal).ToList();
            if (index) typeof(ThemeManager).Assembly.GetType("Playnite.ResourceIndex").GetMethod("Apply").Invoke(null, new object[] { app.Resources }); // Older builds don't have it.
            File.WriteAllText(outFile + ".count", app.Resources.MergedDictionaries.Count.ToString());
            w.WriteLine("keys: " + keys.Count);
            Dump(w, app, keys);
            foreach (var type in new[] { typeof(Border), typeof(Grid), typeof(System.Windows.Controls.Image), typeof(TextBlock), typeof(FrameworkElement) })
                w.WriteLine($"missing {type.Name}: {app.Resources[type] != null} {app.TryFindResource(type) != null}");
            if (fullscreen)
                foreach (var prompts in new[] { FullscreenButtonPrompts.PlayStation, FullscreenButtonPrompts.Xbox, FullscreenButtonPrompts.PlayStation })
                {
                    ThemeManager.ApplyFullscreenButtonPrompts(app, prompts);
                    w.WriteLine("== prompts " + prompts); Dump(w, app, keys.Where(a => a.ToString().Contains("Button")).ToList());
                }
        }
    }

    static IEnumerable<object> Keys(ResourceDictionary d) => d.MergedDictionaries.SelectMany(Keys).Concat(d.Keys.Cast<object>());

    static void Dump(StreamWriter w, Application app, List<object> keys)
    {
        foreach (var key in keys)
        {
            string text;
            try
            {
                var value = app.Resources[key]; var again = app.TryFindResource(key);
                text = $"{(value == null ? "NULL" : value.GetType().Name)} shared={ReferenceEquals(value, again)} {State(value)} {Describe(value, 0)}";
            }
            catch (Exception e) { text = "ERROR " + Root(e); }
            w.WriteLine(key + " = " + text.Replace("\r", "").Replace("\n", " "));
        }
    }

    static string Root(Exception e) { while (e.InnerException != null) e = e.InnerException; return e.GetType().Name + " " + e.Message; }
    static string State(object v) => v is Freezable f ? "frozen=" + f.IsFrozen : v is Style s ? "sealed=" + s.IsSealed : v is FrameworkTemplate t ? "sealed=" + t.IsSealed : "";

    static string Describe(object v, int depth)
    {
        if (v == null || depth > 12) return "-";
        try
        {
            if (v is Style s) return $"{s.TargetType?.Name}[{string.Join(";", s.Setters.OfType<Setter>().Select(a => a.Property?.Name + "=" + Describe(a.Value, depth + 1)))}] triggers={s.Triggers.Count} base=({Describe(s.BasedOn, depth + 1)})";
            if (v is FrameworkTemplate t) { try { return "tree " + Tree(t.LoadContent()); } catch (Exception e) { return "tree ERROR " + Root(e); } }
            if (v is SolidColorBrush b) return b.Color + "/" + b.Opacity;
            if (v is GradientBrush g) return string.Join(",", g.GradientStops.Select(a => a.Color + "@" + a.Offset));
            if (v is ImageBrush i) return "image " + i.ImageSource;
            if (v is TextBlock x) return x.Text + "|" + x.FontFamily;
            return v.ToString();
        }
        catch (Exception e) { return "ERROR " + Root(e); }
    }

    static string Tree(DependencyObject o)
    {
        if (o == null) return "-";
        var look = o is FrameworkElement f ? (f.Style != null ? "S" : "") : "";
        if (o is Border b) look += "," + Describe(b.Background, 9) + "," + b.CornerRadius; if (o is Panel p) look += "," + Describe(p.Background, 9);
        if (o is TextBlock t) look += "," + Describe(t.Foreground, 9) + "," + t.FontSize; if (o is Control c) look += "," + Describe(c.Background, 9) + "," + Describe(c.Foreground, 9);
        return $"{o.GetType().Name}({look})<{string.Join(" ", LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().Select(Tree))}>";
    }
}
