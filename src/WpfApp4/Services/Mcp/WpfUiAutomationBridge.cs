using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfApp4.Services.Mcp;

/// <summary>
/// Executes WPF UI tree inspection, element interaction, window management,
/// screenshot capture, and keyboard automation safely on the WPF UI Dispatcher.
/// </summary>
public static class WpfUiAutomationBridge
{
    public sealed record WindowSnapshot(
        int Index,
        string Title,
        string Type,
        bool IsActive,
        bool IsVisible,
        string WindowState,
        double Left,
        double Top,
        double Width,
        double Height,
        string? DataContextType);

    public sealed record UiElementSnapshot(
        string ElementPath,
        string Type,
        string Name,
        string AutomationId,
        string Text,
        bool IsEnabled,
        bool IsVisible,
        bool IsFocused,
        bool? IsChecked,
        double X,
        double Y,
        double Width,
        double Height,
        string? DataContextType);

    public sealed record WindowControlResult(
        bool Success,
        string Message,
        WindowSnapshot? Window = null,
        string? ScreenshotBase64 = null,
        string? SavedPath = null);

    public sealed record UiInteractResult(
        bool Success,
        string Message,
        string? ElementPath = null,
        Dictionary<string, string?>? Properties = null);

    private static Task<T> InvokeOnUiAsync<T>(Func<T> action, CancellationToken cancellationToken)
    {
        Application? app = Application.Current;
        if (app is null)
        {
            throw new InvalidOperationException("WPF Application.Current is not available in this process.");
        }

        if (app.Dispatcher.CheckAccess())
        {
            return Task.FromResult(action());
        }

        return app.Dispatcher.InvokeAsync(action, System.Windows.Threading.DispatcherPriority.Normal, cancellationToken).Task;
    }

    private static async Task<T> InvokeOnUiAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        Application? app = Application.Current;
        if (app is null)
        {
            throw new InvalidOperationException("WPF Application.Current is not available in this process.");
        }

        if (app.Dispatcher.CheckAccess())
        {
            return await action().ConfigureAwait(true);
        }

        Task<T> onUi = await app.Dispatcher.InvokeAsync(action, System.Windows.Threading.DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(true);
        return await onUi.ConfigureAwait(true);
    }

    public static Task<IReadOnlyList<WindowSnapshot>> ListWindowsAsync(CancellationToken cancellationToken)
    {
        return InvokeOnUiAsync<IReadOnlyList<WindowSnapshot>>(() =>
        {
            Application app = Application.Current!;
            List<WindowSnapshot> result = new(app.Windows.Count);
            for (int i = 0; i < app.Windows.Count; i++)
            {
                if (app.Windows[i] is Window window)
                {
                    result.Add(CreateWindowSnapshot(i, window));
                }
            }

            return result;
        }, cancellationToken);
    }

    public static Task<WindowControlResult> ControlWindowAsync(
        int? windowIndex,
        string? titleContains,
        string action,
        double? left,
        double? top,
        double? width,
        double? height,
        string? outputPath,
        CancellationToken cancellationToken)
    {
        return InvokeOnUiAsync(() =>
        {
            if (!TryResolveWindow(windowIndex, titleContains, out int resolvedIndex, out Window? window) || window is null)
            {
                return new WindowControlResult(false, "Target window was not found.");
            }

            switch (action.ToLowerInvariant())
            {
                case "activate":
                case "focus":
                    if (!window.IsVisible)
                    {
                        window.Show();
                    }

                    if (window.WindowState == WindowState.Minimized)
                    {
                        window.WindowState = WindowState.Normal;
                    }

                    window.Activate();
                    window.Focus();
                    return new WindowControlResult(true, "Window activated.", CreateWindowSnapshot(resolvedIndex, window));

                case "minimize":
                    window.WindowState = WindowState.Minimized;
                    return new WindowControlResult(true, "Window minimized.", CreateWindowSnapshot(resolvedIndex, window));

                case "maximize":
                    window.WindowState = WindowState.Maximized;
                    return new WindowControlResult(true, "Window maximized.", CreateWindowSnapshot(resolvedIndex, window));

                case "restore":
                    window.WindowState = WindowState.Normal;
                    return new WindowControlResult(true, "Window restored.", CreateWindowSnapshot(resolvedIndex, window));

                case "move_resize":
                    if (window.WindowState != WindowState.Normal)
                    {
                        window.WindowState = WindowState.Normal;
                    }

                    if (left.HasValue)
                    {
                        window.Left = left.Value;
                    }

                    if (top.HasValue)
                    {
                        window.Top = top.Value;
                    }

                    if (width.HasValue && width.Value > 0)
                    {
                        window.Width = width.Value;
                    }

                    if (height.HasValue && height.Value > 0)
                    {
                        window.Height = height.Value;
                    }

                    window.UpdateLayout();
                    return new WindowControlResult(true, "Window moved/resized.", CreateWindowSnapshot(resolvedIndex, window));

                case "close":
                    WindowSnapshot snapshotBeforeClose = CreateWindowSnapshot(resolvedIndex, window);
                    window.Close();
                    return new WindowControlResult(true, "Window close requested.", snapshotBeforeClose);

                case "screenshot":
                    return CaptureWindowScreenshot(resolvedIndex, window, outputPath);

                default:
                    return new WindowControlResult(false, $"Unsupported window action '{action}'.");
            }
        }, cancellationToken);
    }

    public static WindowControlResult CaptureDesktopScreenshot(string? outputPath, bool includeBase64)
    {
        int width = Math.Max(1, (int)Math.Round(SystemParameters.PrimaryScreenWidth));
        int height = Math.Max(1, (int)Math.Round(SystemParameters.PrimaryScreenHeight));

        using System.Drawing.Bitmap bmp = new(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(0, 0, 0, 0, new System.Drawing.Size(width, height), System.Drawing.CopyPixelOperation.SourceCopy);
        }

        using MemoryStream ms = new();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        byte[] pngBytes = ms.ToArray();

        string? savedPath = null;
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            savedPath = Path.GetFullPath(outputPath);
            string? dir = Path.GetDirectoryName(savedPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllBytes(savedPath, pngBytes);
        }

        return new WindowControlResult(
            true,
            $"Desktop screenshot captured ({width}x{height}).",
            ScreenshotBase64: includeBase64 ? Convert.ToBase64String(pngBytes) : null,
            SavedPath: savedPath);
    }

    public static Task<IReadOnlyList<UiElementSnapshot>> InspectVisualTreeAsync(
        int? windowIndex,
        string? titleContains,
        int maxDepth,
        string? typeFilter,
        string? nameFilter,
        string? textFilter,
        bool onlyInteractive,
        CancellationToken cancellationToken)
    {
        return InvokeOnUiAsync<IReadOnlyList<UiElementSnapshot>>(() =>
        {
            if (!TryResolveWindow(windowIndex, titleContains, out int resolvedIndex, out Window? window) || window is null)
            {
                return [];
            }

            List<UiElementSnapshot> results = [];
            WalkTree(
                window,
                window,
                $"w{resolvedIndex}",
                depth: 0,
                maxDepth: Math.Clamp(maxDepth, 1, 32),
                typeFilter,
                nameFilter,
                textFilter,
                onlyInteractive,
                results);

            return results;
        }, cancellationToken);
    }

    public static Task<UiInteractResult> InteractWithElementAsync(
        int? windowIndex,
        string? titleContains,
        string? elementPath,
        string? name,
        string? automationId,
        string? text,
        string action,
        string? value,
        int? itemIndex,
        CancellationToken cancellationToken)
    {
        return InvokeOnUiAsync(() =>
        {
            if (!TryResolveWindow(windowIndex, titleContains, out int resolvedIndex, out Window? window) || window is null)
            {
                return new UiInteractResult(false, "Target window was not found.");
            }

            if (!TryFindElement(window, $"w{resolvedIndex}", elementPath, name, automationId, text, out DependencyObject? target, out string matchedPath) || target is null)
            {
                return new UiInteractResult(false, "Target UI element was not found.");
            }

            switch (action.ToLowerInvariant())
            {
                case "click":
                    return ExecuteClick(target, matchedPath);

                case "set_text":
                    return ExecuteSetText(target, matchedPath, value ?? string.Empty);

                case "select_item":
                    return ExecuteSelectItem(target, matchedPath, value, itemIndex);

                case "toggle":
                    return ExecuteToggle(target, matchedPath);

                case "focus":
                    if (target is UIElement focusTarget && CanBeFocused(focusTarget))
                    {
                        return new UiInteractResult(
                            true,
                            FocusElement(focusTarget) ? "Element focused." : "Element has logical focus only: the window has no keyboard focus.",
                            matchedPath);
                    }

                    if (target is UIElement { IsVisible: false })
                    {
                        return new UiInteractResult(false, $"Element '{target.GetType().Name}' is not visible.", matchedPath);
                    }

                    return new UiInteractResult(false, $"Element '{target.GetType().Name}' is not focusable.", matchedPath);

                case "get_properties":
                    return new UiInteractResult(true, "Properties inspected.", matchedPath, ReadElementProperties(target));

                default:
                    return new UiInteractResult(false, $"Unsupported interaction action '{action}'.", matchedPath);
            }
        }, cancellationToken);
    }

    /// <summary>An element ui_interact can focus: focusable, enabled and visible (a collapsed one has no place to focus).</summary>
    public static bool CanBeFocused(UIElement element) => element is { Focusable: true, IsEnabled: true, IsVisible: true };

    /// <summary>
    /// Focuses an element and returns whether keyboard focus reached it. A minimized or background window cannot take
    /// keyboard focus, and <see cref="UIElement.Focus"/> then leaves the logical focus on whatever had it before, which
    /// is where keyboard_send would deliver the keys. So the logical focus is always moved too.
    /// </summary>
    public static bool FocusElement(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.Focus();
        Keyboard.Focus(element);
        if (element.Focusable && element.IsEnabled)
        {
            // Every enclosing focus scope must point down to the element, or leaving the inner scope restores the old focus.
            IInputElement child = element;
            DependencyObject? scope = FocusManager.GetFocusScope(element);
            while (scope is not null)
            {
                FocusManager.SetFocusedElement(scope, child);
                if (scope is not IInputElement scopeElement)
                {
                    break;
                }

                child = scopeElement;
                scope = ParentFocusScope(scope);
            }
        }

        return element.IsKeyboardFocusWithin;
    }

    private static DependencyObject? ParentFocusScope(DependencyObject scope)
    {
        for (DependencyObject? parent = VisualTreeHelper.GetParent(scope); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (FocusManager.GetIsFocusScope(parent))
            {
                return parent;
            }
        }

        return null;
    }

    public static Task<UiInteractResult> SendKeyboardAsync(
        int? windowIndex,
        string? titleContains,
        string? keys,
        string? text,
        ICommandRegistry? commandRegistry,
        bool toElement,
        int holdMs,
        CancellationToken cancellationToken)
    {
        if (toElement && !string.IsNullOrWhiteSpace(keys))
        {
            return SendKeyToElementAsync(windowIndex, titleContains, keys, text, commandRegistry, holdMs, cancellationToken);
        }

        return InvokeOnUiAsync(async () =>
        {
            if (!TryResolveWindow(windowIndex, titleContains, out int resolvedIndex, out Window? window) || window is null)
            {
                return new UiInteractResult(false, "Target window was not found.");
            }

            if (!string.IsNullOrWhiteSpace(keys))
            {
                if (!TryParseKeyChord(keys, out Key key, out ModifierKeys modifiers))
                {
                    return new UiInteractResult(false, $"Could not parse key chord '{keys}'.");
                }

            }

            if (!string.IsNullOrWhiteSpace(keys) && TryParseKeyChord(keys, out Key appKey, out ModifierKeys appModifiers))
            {
                // 1. Check matching Window InputBindings (works even when window is not OS-foreground)
                foreach (InputBinding binding in window.InputBindings)
                {
                    if (binding is KeyBinding keyBinding
                        && keyBinding.Key == appKey
                        && keyBinding.Modifiers == appModifiers
                        && keyBinding.Command is { } cmd
                        && cmd.CanExecute(keyBinding.CommandParameter))
                    {
                        cmd.Execute(keyBinding.CommandParameter);
                        return new UiInteractResult(true, $"Executed KeyBinding for '{keys}'.", $"w{resolvedIndex}");
                    }
                }

                // 2. Check registered command palette shortcuts (e.g. Ctrl+4, Ctrl+K, Ctrl+,)
                if (commandRegistry is not null)
                {
                    string normalizedChord = keys.Trim();
                    CommandPaletteItem? matchingCommand = commandRegistry.Commands.FirstOrDefault(
                        c => string.Equals(c.ShortcutGesture, normalizedChord, StringComparison.OrdinalIgnoreCase));
                    if (matchingCommand is not null)
                    {
                        await matchingCommand.Execute().ConfigureAwait(true);
                        return new UiInteractResult(true, $"Executed command '{matchingCommand.Id}' via shortcut '{keys}'.", $"w{resolvedIndex}");
                    }
                }

                // 3. Dispatch native WPF KeyDown/KeyUp events through InputManager
                IInputElement target = Keyboard.FocusedElement ?? window;
                PresentationSource? source = PresentationSource.FromVisual(window);
                if (source is not null)
                {
                    int timestamp = Environment.TickCount;
                    KeyEventArgs keyDown = new(Keyboard.PrimaryDevice, source, timestamp, appKey)
                    {
                        RoutedEvent = Keyboard.KeyDownEvent
                    };
                    InputManager.Current.ProcessInput(keyDown);

                    KeyEventArgs keyUp = new(Keyboard.PrimaryDevice, source, timestamp + 1, appKey)
                    {
                        RoutedEvent = Keyboard.KeyUpEvent
                    };
                    InputManager.Current.ProcessInput(keyUp);
                }
            }

            if (!string.IsNullOrEmpty(text))
            {
                IInputElement? focused = Keyboard.FocusedElement ?? FocusManager.GetFocusedElement(window);
                if (focused is TextBox textBox)
                {
                    int caret = textBox.CaretIndex;
                    textBox.Text = textBox.Text.Insert(caret, text);
                    textBox.CaretIndex = caret + text.Length;
                    textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                    return new UiInteractResult(true, $"Typed text into TextBox '{textBox.Name}'.", $"w{resolvedIndex}");
                }

                TextCompositionManager.StartComposition(
                    new TextComposition(InputManager.Current, focused ?? window, text));
            }

            return new UiInteractResult(true, "Keyboard input processed.", $"w{resolvedIndex}");
        }, cancellationToken);
    }

    private sealed record HeldKey(UiInteractResult Result, UIElement? Target, PresentationSource? Source, Key Key, ModifierKeys Modifiers);

    /// <summary>
    /// Raises PreviewKeyDown on the focused element (skipping application shortcuts), so emulator keyboard
    /// behaviors receive the chord with its modifiers, and releases it after <paramref name="holdMs"/>.
    /// The pause is needed because an emulated machine only sees keys that are down while it scans them.
    /// </summary>
    private static async Task<UiInteractResult> SendKeyToElementAsync(
        int? windowIndex,
        string? titleContains,
        string keys,
        string? text,
        ICommandRegistry? commandRegistry,
        int holdMs,
        CancellationToken cancellationToken)
    {
        HeldKey held = await InvokeOnUiAsync(() => PressKeyOnElement(windowIndex, titleContains, keys), cancellationToken).ConfigureAwait(false);
        if (held.Target is not { } target || held.Source is not { } source)
        {
            return held.Result;
        }

        try
        {
            await Task.Delay(holdMs, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Always release, also after cancellation: a stuck key would corrupt later input.
            _ = await InvokeOnUiAsync(
                () => RaiseKey(target, source, held.Key, held.Modifiers, Keyboard.PreviewKeyUpEvent),
                CancellationToken.None).ConfigureAwait(false);
        }

        return string.IsNullOrEmpty(text)
            ? held.Result
            : await SendKeyboardAsync(windowIndex, titleContains, null, text, commandRegistry, false, holdMs, cancellationToken).ConfigureAwait(false);
    }

    private static HeldKey PressKeyOnElement(int? windowIndex, string? titleContains, string keys)
    {
        static HeldKey Fail(string message) => new(new UiInteractResult(false, message), null, null, Key.None, ModifierKeys.None);

        if (!TryResolveWindow(windowIndex, titleContains, out int resolvedIndex, out Window? window) || window is null)
        {
            return Fail("Target window was not found.");
        }

        if (!TryParseKeyChord(keys, out Key key, out ModifierKeys modifiers))
        {
            return Fail($"Could not parse key chord '{keys}'.");
        }

        if ((Keyboard.FocusedElement ?? FocusManager.GetFocusedElement(window)) is not UIElement target
            || PresentationSource.FromVisual(window) is not { } source)
        {
            return Fail("No focused element. Focus one first with ui_interact action 'focus'.");
        }

        bool handled = RaiseKey(target, source, key, modifiers, Keyboard.PreviewKeyDownEvent);
        UiInteractResult result = new(true, $"Sent '{key}' ({modifiers}) to {target.GetType().Name}; handled={handled}.", $"w{resolvedIndex}");
        return new HeldKey(result, target, source, key, modifiers);
    }

    private static bool RaiseKey(UIElement target, PresentationSource source, Key key, ModifierKeys modifiers, RoutedEvent routedEvent)
    {
        InputModifiers.Override = modifiers;
        try
        {
            KeyEventArgs args = new(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = routedEvent };
            target.RaiseEvent(args);
            return args.Handled;
        }
        finally
        {
            InputModifiers.Override = null;
        }
    }

    private static bool TryResolveWindow(int? windowIndex, string? titleContains, out int resolvedIndex, out Window? window)
    {
        Application app = Application.Current!;
        if (app.Windows.Count == 0)
        {
            resolvedIndex = -1;
            window = null;
            return false;
        }

        if (windowIndex.HasValue)
        {
            if (windowIndex.Value >= 0 && windowIndex.Value < app.Windows.Count && app.Windows[windowIndex.Value] is Window indexed)
            {
                resolvedIndex = windowIndex.Value;
                window = indexed;
                return true;
            }

            resolvedIndex = -1;
            window = null;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(titleContains))
        {
            for (int i = 0; i < app.Windows.Count; i++)
            {
                if (app.Windows[i] is Window candidate
                    && candidate.Title.Contains(titleContains, StringComparison.OrdinalIgnoreCase))
                {
                    resolvedIndex = i;
                    window = candidate;
                    return true;
                }
            }

            resolvedIndex = -1;
            window = null;
            return false;
        }

        // Default: active window, else MainWindow, else first window
        for (int i = 0; i < app.Windows.Count; i++)
        {
            if (app.Windows[i] is Window active && active.IsActive)
            {
                resolvedIndex = i;
                window = active;
                return true;
            }
        }

        if (app.MainWindow is { } main)
        {
            for (int i = 0; i < app.Windows.Count; i++)
            {
                if (ReferenceEquals(app.Windows[i], main))
                {
                    resolvedIndex = i;
                    window = main;
                    return true;
                }
            }
        }

        resolvedIndex = 0;
        window = app.Windows[0];
        return window is not null;
    }

    private static WindowSnapshot CreateWindowSnapshot(int index, Window window) =>
        new(
            index,
            window.Title,
            window.GetType().FullName ?? window.GetType().Name,
            window.IsActive,
            window.IsVisible,
            window.WindowState.ToString(),
            window.Left,
            window.Top,
            window.ActualWidth > 0 ? window.ActualWidth : window.Width,
            window.ActualHeight > 0 ? window.ActualHeight : window.Height,
            window.DataContext?.GetType().FullName);

    private static WindowControlResult CaptureWindowScreenshot(int index, Window window, string? outputPath)
    {
        int pixelWidth = Math.Max(1, (int)Math.Round(window.ActualWidth));
        int pixelHeight = Math.Max(1, (int)Math.Round(window.ActualHeight));

        RenderTargetBitmap rtb = new(pixelWidth, pixelHeight, 96.0, 96.0, PixelFormats.Pbgra32);
        DrawingVisual backdrop = new();
        using (DrawingContext dc = backdrop.RenderOpen())
        {
            System.Windows.Media.Brush fill = window.Background is SolidColorBrush scb && scb.Color.A > 0
                ? scb
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x20));
            dc.DrawRectangle(fill, null, new Rect(0, 0, pixelWidth, pixelHeight));
            dc.DrawRectangle(new VisualBrush(window), null, new Rect(0, 0, pixelWidth, pixelHeight));
        }

        rtb.Render(backdrop);

        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using MemoryStream ms = new();
        encoder.Save(ms);
        byte[] pngBytes = ms.ToArray();

        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            string fullPath = Path.GetFullPath(outputPath);
            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllBytes(fullPath, pngBytes);
            return new WindowControlResult(true, $"Screenshot saved ({pixelWidth}x{pixelHeight}).", CreateWindowSnapshot(index, window), SavedPath: fullPath);
        }

        return new WindowControlResult(
            true,
            $"Screenshot captured ({pixelWidth}x{pixelHeight}).",
            CreateWindowSnapshot(index, window),
            ScreenshotBase64: Convert.ToBase64String(pngBytes));
    }

    private static void WalkTree(
        Window rootWindow,
        DependencyObject node,
        string path,
        int depth,
        int maxDepth,
        string? typeFilter,
        string? nameFilter,
        string? textFilter,
        bool onlyInteractive,
        List<UiElementSnapshot> results)
    {
        if (depth > maxDepth)
        {
            return;
        }

        UiElementSnapshot snapshot = CreateElementSnapshot(rootWindow, node, path);

        bool matchesType = string.IsNullOrWhiteSpace(typeFilter)
            || snapshot.Type.Contains(typeFilter, StringComparison.OrdinalIgnoreCase);
        bool matchesName = string.IsNullOrWhiteSpace(nameFilter)
            || snapshot.Name.Contains(nameFilter, StringComparison.OrdinalIgnoreCase)
            || snapshot.AutomationId.Contains(nameFilter, StringComparison.OrdinalIgnoreCase);
        bool matchesText = string.IsNullOrWhiteSpace(textFilter)
            || snapshot.Text.Contains(textFilter, StringComparison.OrdinalIgnoreCase);
        bool matchesInteractive = !onlyInteractive || IsInteractiveControl(node);

        if (matchesType && matchesName && matchesText && matchesInteractive)
        {
            results.Add(snapshot);
        }

        int childCount = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < childCount; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            WalkTree(rootWindow, child, $"{path}/{i}", depth + 1, maxDepth, typeFilter, nameFilter, textFilter, onlyInteractive, results);
        }
    }

    private static bool TryFindElement(
        Window rootWindow,
        string rootPath,
        string? elementPath,
        string? name,
        string? automationId,
        string? text,
        out DependencyObject? found,
        out string matchedPath)
    {
        return FindRecursive(rootWindow, rootPath, elementPath, name, automationId, text, out found, out matchedPath);
    }

    private static bool FindRecursive(
        DependencyObject node,
        string path,
        string? elementPath,
        string? name,
        string? automationId,
        string? text,
        out DependencyObject? found,
        out string matchedPath)
    {
        if (!string.IsNullOrWhiteSpace(elementPath))
        {
            if (string.Equals(path, elementPath, StringComparison.OrdinalIgnoreCase))
            {
                found = node;
                matchedPath = path;
                return true;
            }
        }
        else
        {
            string nodeName = node is FrameworkElement fe ? fe.Name : string.Empty;
            string nodeAutoId = AutomationProperties.GetAutomationId(node) ?? string.Empty;
            string nodeText = ExtractText(node);

            bool nameOk = string.IsNullOrWhiteSpace(name) || string.Equals(nodeName, name, StringComparison.OrdinalIgnoreCase);
            bool autoOk = string.IsNullOrWhiteSpace(automationId) || string.Equals(nodeAutoId, automationId, StringComparison.OrdinalIgnoreCase);
            bool textOk = string.IsNullOrWhiteSpace(text) || nodeText.Contains(text, StringComparison.OrdinalIgnoreCase);

            bool anyCriterion = !string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(automationId) || !string.IsNullOrWhiteSpace(text);
            if (anyCriterion && nameOk && autoOk && textOk)
            {
                found = node;
                matchedPath = path;
                return true;
            }
        }

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            if (FindRecursive(VisualTreeHelper.GetChild(node, i), $"{path}/{i}", elementPath, name, automationId, text, out found, out matchedPath))
            {
                return true;
            }
        }

        found = null;
        matchedPath = string.Empty;
        return false;
    }

    private static UiElementSnapshot CreateElementSnapshot(Window rootWindow, DependencyObject node, string path)
    {
        string name = node is FrameworkElement fe ? fe.Name : string.Empty;
        string automationId = AutomationProperties.GetAutomationId(node) ?? string.Empty;
        string text = ExtractText(node);
        bool isEnabled = node is not UIElement ui || ui.IsEnabled;
        bool isVisible = node is not UIElement uiVis || uiVis.IsVisible;
        bool isFocused = node is UIElement uiFocus && uiFocus.IsKeyboardFocusWithin;
        bool? isChecked = node is ToggleButton tb ? tb.IsChecked : null;

        double x = 0, y = 0, w = 0, h = 0;
        if (node is FrameworkElement elem && elem.IsVisible)
        {
            w = elem.ActualWidth;
            h = elem.ActualHeight;
            try
            {
                System.Windows.Point pt = elem.TransformToAncestor(rootWindow).Transform(new System.Windows.Point(0, 0));
                x = Math.Round(pt.X, 1);
                y = Math.Round(pt.Y, 1);
            }
            catch (InvalidOperationException)
            {
                // Not connected to ancestor visual yet.
            }
        }

        string? dataContextType = node is FrameworkElement dcFe ? dcFe.DataContext?.GetType().Name : null;

        return new UiElementSnapshot(
            path,
            node.GetType().Name,
            name,
            automationId,
            text,
            isEnabled,
            isVisible,
            isFocused,
            isChecked,
            x,
            y,
            Math.Round(w, 1),
            Math.Round(h, 1),
            dataContextType);
    }

    private static bool IsInteractiveControl(DependencyObject node) =>
        node is ButtonBase or TextBoxBase or Selector or Slider or MenuItem or TabItem;

    private static string ExtractText(DependencyObject node) => node switch
    {
        TextBlock tb => tb.Text ?? string.Empty,
        TextBox tx => tx.Text ?? string.Empty,
        ComboBox cb => cb.SelectedItem?.ToString() ?? cb.Text ?? string.Empty,
        ContentControl cc when cc.Content is string s => s,
        HeaderedContentControl hcc when hcc.Header is string s => s,
        Window w => w.Title ?? string.Empty,
        _ => string.Empty
    };

    private static UiInteractResult ExecuteClick(DependencyObject target, string path)
    {
        if (target is ButtonBase button)
        {
            if (button is ToggleButton toggle)
            {
                toggle.IsChecked = !(toggle.IsChecked ?? false);
            }

            if (button.Command is { } command && command.CanExecute(button.CommandParameter))
            {
                command.Execute(button.CommandParameter);
                return new UiInteractResult(true, $"Clicked '{button.GetType().Name}' (executed Command).", path);
            }

            if (UIElementAutomationPeer.CreatePeerForElement(button)?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
            {
                invoke.Invoke();
                return new UiInteractResult(true, $"Clicked '{button.GetType().Name}' (via InvokeProvider).", path);
            }

            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            return new UiInteractResult(true, $"Clicked '{button.GetType().Name}' (via ClickEvent).", path);
        }

        if (target is UIElement uiElement)
        {
            uiElement.Focus();
            return new UiInteractResult(true, $"Focused non-button element '{target.GetType().Name}'.", path);
        }

        return new UiInteractResult(false, $"Element '{target.GetType().Name}' cannot be clicked.", path);
    }

    private static UiInteractResult ExecuteSetText(DependencyObject target, string path, string value)
    {
        if (target is TextBox textBox)
        {
            textBox.Focus();
            textBox.Text = value;
            textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            return new UiInteractResult(true, $"Set TextBox text to '{value}'.", path);
        }

        return new UiInteractResult(false, $"Element '{target.GetType().Name}' is not a TextBox.", path);
    }

    private static UiInteractResult ExecuteSelectItem(DependencyObject target, string path, string? value, int? itemIndex)
    {
        if (target is not Selector selector)
        {
            return new UiInteractResult(false, $"Element '{target.GetType().Name}' is not a Selector (ComboBox/ListBox).", path);
        }

        if (itemIndex.HasValue)
        {
            if (itemIndex.Value < 0 || itemIndex.Value >= selector.Items.Count)
            {
                return new UiInteractResult(false, $"Item index {itemIndex.Value} is out of range (0..{selector.Items.Count - 1}).", path);
            }

            selector.SelectedIndex = itemIndex.Value;
            return new UiInteractResult(true, $"Selected item at index {itemIndex.Value} ('{selector.SelectedItem}').", path);
        }

        if (!string.IsNullOrWhiteSpace(value))
        {
            for (int i = 0; i < selector.Items.Count; i++)
            {
                object? item = selector.Items[i];
                string itemText = item?.ToString() ?? string.Empty;
                PropertyInfo? nameProp = item?.GetType().GetProperty("Name");
                string propText = nameProp?.GetValue(item)?.ToString() ?? string.Empty;

                if (itemText.Contains(value, StringComparison.OrdinalIgnoreCase)
                    || propText.Contains(value, StringComparison.OrdinalIgnoreCase))
                {
                    selector.SelectedIndex = i;
                    return new UiInteractResult(true, $"Selected item '{(string.IsNullOrEmpty(propText) ? itemText : propText)}' (index {i}).", path);
                }
            }

            return new UiInteractResult(false, $"No item matching '{value}' found in Selector.", path);
        }

        return new UiInteractResult(false, "Provide either 'itemIndex' or 'value' for select_item.", path);
    }

    private static UiInteractResult ExecuteToggle(DependencyObject target, string path)
    {
        if (target is ToggleButton toggle)
        {
            toggle.IsChecked = !(toggle.IsChecked ?? false);
            return new UiInteractResult(true, $"Toggled '{toggle.GetType().Name}' to {toggle.IsChecked}.", path);
        }

        return new UiInteractResult(false, $"Element '{target.GetType().Name}' is not a ToggleButton.", path);
    }

    private static Dictionary<string, string?> ReadElementProperties(DependencyObject target)
    {
        Dictionary<string, string?> props = new(StringComparer.Ordinal)
        {
            ["ElementType"] = target.GetType().FullName
        };

        if (target is FrameworkElement fe)
        {
            props["Name"] = fe.Name;
            props["ActualWidth"] = fe.ActualWidth.ToString("F1", CultureInfo.InvariantCulture);
            props["ActualHeight"] = fe.ActualHeight.ToString("F1", CultureInfo.InvariantCulture);
            props["IsEnabled"] = fe.IsEnabled.ToString();
            props["Visibility"] = fe.Visibility.ToString();

            if (fe.DataContext is { } dc)
            {
                props["DataContext.Type"] = dc.GetType().FullName;
                foreach (PropertyInfo pi in dc.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!pi.CanRead || pi.GetIndexParameters().Length > 0)
                    {
                        continue;
                    }

                    if (pi.PropertyType.IsPrimitive || pi.PropertyType == typeof(string) || pi.PropertyType.IsEnum || pi.PropertyType == typeof(decimal))
                    {
                        try
                        {
                            props[$"DataContext.{pi.Name}"] = pi.GetValue(dc)?.ToString();
                        }
                        catch (TargetInvocationException)
                        {
                            // Skip properties that throw on read.
                        }
                    }
                }
            }
        }

        return props;
    }

    public static bool TryParseKeyChord(string chord, out Key key, out ModifierKeys modifiers)
    {
        key = Key.None;
        modifiers = ModifierKeys.None;

        if (string.IsNullOrWhiteSpace(chord))
        {
            return false;
        }

        string[] parts = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string raw in parts)
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= ModifierKeys.Control;
                    break;
                case "ALT":
                    modifiers |= ModifierKeys.Alt;
                    break;
                case "SHIFT":
                    modifiers |= ModifierKeys.Shift;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= ModifierKeys.Windows;
                    break;
                case ",":
                case "COMMA":
                    key = Key.OemComma;
                    break;
                case ".":
                case "PERIOD":
                    key = Key.OemPeriod;
                    break;
                case "ESC":
                    key = Key.Escape;
                    break;
                case "ENTER":
                case "RETURN":
                    key = Key.Return;
                    break;
                case "SPACE":
                    key = Key.Space;
                    break;
                default:
                    if (raw.Length == 1 && char.IsDigit(raw[0]))
                    {
                        key = Key.D0 + (raw[0] - '0');
                    }
                    else if (Enum.TryParse(raw, ignoreCase: true, out Key parsed))
                    {
                        key = parsed;
                    }
                    else
                    {
                        return false;
                    }

                    break;
            }
        }

        return key != Key.None;
    }
}
