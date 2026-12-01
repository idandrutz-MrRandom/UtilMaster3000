using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

// ======================================================
// THE CATALOG - WHAT THE KIT HAS, FOUND BY CODE
// Every public component of the kit carries [KitComponent("Group", "what it is")]; a component that can be shown on its own also
// has one static method marked [KitSample] that returns a ready control. KitCatalog finds them all, so nobody (person or AI) has
// to keep a list up to date: add the attribute and the component is in the catalog, the gallery and Describe().
// ======================================================

/// <summary>Marks a class as a component of the kit. Group is a folder-like heading (Controls, Motion ...).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class KitComponentAttribute : Attribute
{
    public KitComponentAttribute(string group, string summary)
    {
        Group = group;
        Summary = summary;
    }

    public string Group { get; }

    /// <summary>One sentence: what it is and when to use it.</summary>
    public string Summary { get; }
}

/// <summary>Marks the one static method of a component that returns a control showing it with example data (for the gallery and tests).</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class KitSampleAttribute : Attribute
{
}

/// <summary>One component found by <see cref="KitCatalog"/>.</summary>
public sealed record KitEntry(Type Type, string Group, string Summary, Func<Control>? Sample)
{
    public string Name => Type.Name;
}

public static class KitCatalog
{
    private static List<KitEntry>? all;

    /// <summary>Every component of the kit, by group then name.</summary>
    public static IReadOnlyList<KitEntry> All => all ??= Scan();

    private static List<KitEntry> Scan()
    {
        List<KitEntry> found = new();

        foreach (Type type in typeof(KitCatalog).Assembly.GetTypes())
        {
            KitComponentAttribute? info = type.GetCustomAttribute<KitComponentAttribute>();

            if (info == null)
                continue;

            MethodInfo? sample = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.GetCustomAttribute<KitSampleAttribute>() != null && m.GetParameters().Length == 0 && typeof(Control).IsAssignableFrom(m.ReturnType));

            found.Add(new KitEntry(type, info.Group, info.Summary, sample == null ? null : () => (Control)sample.Invoke(null, null)!));
        }

        return found.OrderBy(e => e.Group).ThenBy(e => e.Name).ToList();
    }

    /// <summary>The catalog as text (a markdown table), for docs and for an AI that wants to know what exists before it writes anything.</summary>
    public static string Describe()
    {
        StringBuilder text = new();
        text.AppendLine("| Group | Component | What |");
        text.AppendLine("|---|---|---|");

        foreach (KitEntry e in All)
            text.AppendLine($"| {e.Group} | {e.Name} | {e.Summary} |");

        return text.ToString();
    }
}
