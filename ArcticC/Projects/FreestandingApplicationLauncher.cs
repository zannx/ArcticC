using System.Globalization;
using System.Xml.Linq;
using ArcticC.Compiler;

namespace ArcticC.Projects;

internal sealed record ApplicationFileEdit(string Path, string? Original, string Updated);

internal static class FreestandingApplicationLauncher
{
    private const string PanelName = "nadzorna-plosca.arcticui";
    private const string PageStem = "moje-aplikacije";
    private const string PageTitle = "Moje aplikacije";
    private const int RowsPerPage = 10;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static IReadOnlyList<string> GetEditableFiles(string desktopPath)
    {
        desktopPath = Path.GetFullPath(desktopPath);
        string directory = Path.GetDirectoryName(desktopPath)!;
        var files = new List<string> { desktopPath };
        // Saving either open layout can change which one holds the launcher.
        if (VisualMarkup.TryResolveApplicationLayoutPath(directory, PanelName, out string? panelPath))
            files.Add(panelPath);

        var pages = new List<(int Number, string Path)>();
        foreach (string path in Directory.EnumerateFiles(directory))
        {
            if (GetPageNumber(Path.GetFileName(path)) is { } number)
                pages.Add((number, path));
        }

        files.AddRange(pages.OrderBy(page => page.Number).Select(page => page.Path));
        return files;
    }

    internal static IReadOnlyList<ApplicationFileEdit> Plan(string desktopPath, string applicationLayoutPath, string title)
    {
        LauncherHost host = FindHost(desktopPath);
        string directory = Path.GetDirectoryName(host.Path)!;
        string route = Path.GetRelativePath(directory, Path.GetFullPath(applicationLayoutPath)).Replace('\\', '/');
        if (!route.EndsWith(ProjectWorkspace.LayoutExtension, StringComparison.OrdinalIgnoreCase) ||
            !route.Split('/').All(ProjectEntries.IsValidName) || GetPageNumber(route) is not null ||
            PathComparer.Equals(route, Path.GetFileName(desktopPath)) ||
            PathComparer.Equals(route, Path.GetFileName(host.Path)))
            throw new VisualMarkupException($"Aplikacija mora imeti svojo postavitev znotraj mape '{directory}'.");

        var edits = new List<ApplicationFileEdit>();
        int number = 1;
        while (true)
        {
            string path = Path.Combine(directory, GetPageName(number));
            string? source = ReadIfPresent(path);
            if (source is null)
            {
                string applicationButton = MakeButton(title, route, width: 500);
                string newPage = $$"""
                    <Form Title="{{PageTitle}}" Width="560" FontSize="16" Background="#122437" Foreground="#E5F0F6" CornerRadius="14"
                          TitleBarBackground="#183447" TitleBarForeground="#F5FAFC" ControlBackground="#27475C"
                          ControlForeground="#E5F0F6" CloseBackground="#873C45">
                        {{applicationButton}}
                    </Form>
                    """ + "\n";
                _ = VisualMarkup.Parse(newPage, path);
                edits.Add(new ApplicationFileEdit(path, null, newPage));
                break;
            }

            VisualDesignerLayout page = VisualDesignerLayout.Parse(source, path);
            if (!IsOrdinaryForm(page.Root))
                throw new VisualMarkupException($"'{path}' mora biti običajen Form za zaganjalnike aplikacij.");

            string[] declaredRoutes = EnumerateRoutes(page.Root).ToArray();
            if (declaredRoutes.Contains(route, PathComparer))
                break;

            int[] linkedPages = declaredRoutes.Select(GetPageNumber).OfType<int>().Distinct().ToArray();
            if (linkedPages.Length > 1 || (linkedPages.Length == 1 && linkedPages[0] <= number))
                throw new VisualMarkupException($"'{path}' lahko odpre eno samo naslednjo stran zaganjalnikov.");

            if (linkedPages.Length == 1)
            {
                number = linkedPages[0];
                continue;
            }

            int buttonWidth = Math.Clamp((page.Root.Width ?? 560) - 40, 100, 500);
            if (page.Root.Children.Count < RowsPerPage)
            {
                string updated = page.AppendWidgetMarkup(page.Root.Id, MakeButton(title, route, buttonWidth));
                edits.Add(new ApplicationFileEdit(path, source, updated));
                break;
            }

            if (number == int.MaxValue)
                throw new VisualMarkupException($"'{path}' nima veljavne številke za naslednjo stran.");

            string nextButton = MakeButton("Naslednja stran", GetPageName(++number), buttonWidth);
            edits.Add(new ApplicationFileEdit(path, source, page.AppendWidgetMarkup(page.Root.Id, nextButton)));
        }

        // A newly linked page must be published before its predecessor.
        edits.Reverse();
        if (!EnumerateRoutes(host.Design.Root).Contains(GetPageName(1), PathComparer))
        {
            string hostButton = MakeButton(PageTitle, GetPageName(1), host.ButtonWidth);
            string updated = host.Design.AppendWidgetMarkup(host.ContainerId, hostButton);
            edits.Add(new ApplicationFileEdit(host.Path, host.Source, updated));
        }

        return edits;
    }

    private static LauncherHost FindHost(string desktopPath)
    {
        desktopPath = Path.GetFullPath(desktopPath);
        string? desktopSource = ReadIfPresent(desktopPath);
        if (desktopSource is null)
            throw new VisualMarkupException($"Postavitev namizja '{desktopPath}' ne obstaja.");

        VisualDesignerLayout desktop = VisualDesignerLayout.Parse(desktopSource, desktopPath);
        if (desktop.Root.Role != VisualWidgetRole.Desktop)
            throw new VisualMarkupException($"'{desktopPath}' mora vsebovati Window z vlogo Desktop.");

        string directory = Path.GetDirectoryName(desktopPath)!;
        string[] routes = EnumerateRoutes(desktop.Root).ToArray();
        if (!routes.Contains(GetPageName(1), PathComparer) &&
            VisualMarkup.TryResolveApplicationLayoutPath(directory, PanelName, out string? panelPath) &&
            (routes.Contains(PanelName, PathComparer) ||
             FreestandingVisualLayout.GetApplicationLayoutPaths(desktopPath).Contains(panelPath, PathComparer)))
        {
            string panelSource = File.ReadAllText(panelPath);
            VisualDesignerLayout panel = VisualDesignerLayout.Parse(panelSource, panelPath);
            if (IsOrdinaryForm(panel.Root))
            {
                int buttonWidth = Math.Clamp((panel.Root.Width ?? 320) - 40, 100, 256);
                return new LauncherHost(panelPath, panelSource, panel, panel.Root.Id, buttonWidth);
            }
        }

        VisualDesignNode? startMenu = desktop.Root.Children.FirstOrDefault(child => child.Role == VisualWidgetRole.StartMenu);
        if (startMenu is null)
            throw new VisualMarkupException($"Namizje '{desktopPath}' nima menija Start za zaganjalnik aplikacij.");

        int startButtonWidth = Math.Clamp((startMenu.Width ?? 328) - 40, 100, 288);
        return new LauncherHost(desktopPath, desktopSource, desktop, startMenu.Id, startButtonWidth);
    }

    private static string? ReadIfPresent(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }

        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new VisualMarkupException($"'{path}' mora biti običajna datoteka postavitve projekta.");

        return File.ReadAllText(path);
    }

    private static bool IsOrdinaryForm(VisualDesignNode root) =>
        root.Kind == VisualWidgetKind.Form && !root.Terminal && !root.ProcessWindow;

    private static IEnumerable<string> EnumerateRoutes(VisualDesignNode node)
    {
        if (node.OpenLayout is { } route)
            yield return route.Replace('\\', '/');

        foreach (VisualDesignNode child in node.Children)
            foreach (string childRoute in EnumerateRoutes(child))
                yield return childRoute;
    }

    private static string MakeButton(string title, string route, int width) =>
        new XElement("Button", new XAttribute("Text", title), new XAttribute("Open", route), new XAttribute("Width", width),
            new XAttribute("Height", 36), new XAttribute("FontSize", 16), new XAttribute("Background", "#245267"),
            new XAttribute("CornerRadius", 8)).ToString(SaveOptions.DisableFormatting);

    private static string GetPageName(int number) => number == 1
        ? PageStem + ProjectWorkspace.LayoutExtension
        : PageStem + "-" + number.ToString(CultureInfo.InvariantCulture) + ProjectWorkspace.LayoutExtension;

    private static int? GetPageNumber(string route)
    {
        if (PathComparer.Equals(route, GetPageName(1)))
            return 1;

        int numberStart = PageStem.Length + 1;
        int numberLength = route.Length - numberStart - ProjectWorkspace.LayoutExtension.Length;
        if (numberLength > 0 &&
            int.TryParse(route.AsSpan(numberStart, numberLength), NumberStyles.None, CultureInfo.InvariantCulture, out int number) &&
            number >= 2 && PathComparer.Equals(route, GetPageName(number)))
            return number;

        return null;
    }

    private sealed record LauncherHost(string Path, string Source, VisualDesignerLayout Design, int ContainerId, int ButtonWidth);
}
