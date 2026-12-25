using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Input;

namespace GameClient;

internal static class SdlInput
{
    private const string Sdl = "GameClientSDL";

    // SDL scancodes for the physical shortcut keys on a US keyboard.
    private static readonly (int ScanCode, Keys Key)[] ShortcutKeys =
    {
        (4, Keys.A), (6, Keys.C), (7, Keys.D), (25, Keys.V),
        (27, Keys.X), (28, Keys.Y), (29, Keys.Z)
    };

    static SdlInput()
    {
        // Use the SDL2 binary shipped with MonoGame DesktopGL on each platform.
        NativeLibrary.SetDllImportResolver(typeof(SdlInput).Assembly, (name, assembly, path) =>
        {
            if (name != Sdl) return IntPtr.Zero;
            string library = OperatingSystem.IsMacOS() ? "libSDL2-2.0.0.dylib" :
                OperatingSystem.IsWindows() ? "SDL2.dll" : "libSDL2-2.0.so.0";
            return NativeLibrary.Load(library, assembly, path);
        });
    }

    [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr SDL_GetKeyboardState(out int count);

    [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)]
    private static extern int SDL_GetKeyFromScancode(int scanCode);

    [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)]
    private static extern int SDL_SetClipboardText([MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr SDL_GetClipboardText();

    [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_free(IntPtr pointer);

    [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_GL_GetDrawableSize(IntPtr window, out int width, out int height);

    // SDL window dimensions can be logical points; the GL drawable is in pixels.
    public static void GetDrawableSize(IntPtr window, out int width, out int height) =>
        SDL_GL_GetDrawableSize(window, out width, out height);

    public static void SyncDrawableResolution(Microsoft.Xna.Framework.GameWindow window,
        Microsoft.Xna.Framework.Graphics.GraphicsDevice device)
    {
        GetDrawableSize(window.Handle, out int width, out int height);
        if (width <= 0 || height <= 0) return;
        var surface = device.PresentationParameters;
        if (surface.BackBufferWidth == width && surface.BackBufferHeight == height) return;
        // DesktopGL draws to SDL's default framebuffer. ApplyChanges would also
        // resize the logical window, which is incorrect when points != pixels.
        surface.BackBufferWidth = width;
        surface.BackBufferHeight = height;
        device.Viewport = new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, width, height);
        device.ScissorRectangle = new Microsoft.Xna.Framework.Rectangle(0, 0, width, height);
    }

    public static void AddLayoutShortcuts(bool[] down)
    {
        bool control = down[(int)Keys.LeftControl] || down[(int)Keys.RightControl];
        bool alt = down[(int)Keys.LeftAlt] || down[(int)Keys.RightAlt];
        if (!control || alt) return;

        // MonoGame's SDL key mapping can omit letters outside the Latin alphabet.
        var state = SDL_GetKeyboardState(out int count);
        foreach (var (scanCode, key) in ShortcutKeys)
        {
            if (scanCode < count && Marshal.ReadByte(state, scanCode) != 0 &&
                SDL_GetKeyFromScancode(scanCode) is < ' ' or > '~')
                down[(int)key] = true;
        }
    }

    public static void PollPhysicalAlphanumericPresses(bool[] previousDown, List<char> pressed, bool emit)
    {
        pressed.Clear();
        var state = SDL_GetKeyboardState(out int count);
        int limit = Math.Min(count, previousDown.Length);

        // SDL scancodes: A..Z (4..29), 1..9 (30..38), 0 (39), KP_1..KP_9 (89..97), KP_0 (98)
        for (int sc = 4; sc < limit; sc++)
        {
            char mapped = sc switch
            {
                >= 4 and <= 29 => (char)('a' + (sc - 4)),
                >= 30 and <= 38 => (char)('1' + (sc - 30)),
                39 => '0',
                >= 89 and <= 97 => (char)('1' + (sc - 89)),
                98 => '0',
                _ => '\0'
            };
            if (mapped == '\0') continue;

            bool down = Marshal.ReadByte(state, sc) != 0;
            if (emit && down && !previousDown[sc])
                pressed.Add(mapped);
            previousDown[sc] = down;
        }
    }

    public static bool TryCopy(string text) => SDL_SetClipboardText(text) == 0;

    public static string Read()
    {
        var pointer = SDL_GetClipboardText();
        try { return Marshal.PtrToStringUTF8(pointer) ?? string.Empty; }
        finally { SDL_free(pointer); }
    }
}
