#define WIN32_LEAN_AND_MEAN
#define COBJMACROS
#include <windows.h>
#include <commdlg.h>
#include <shellapi.h>
#include <wincodec.h>
#include <limits.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>

enum { CMD_OPEN = 1, CMD_RESTORE, CMD_EXIT, CMD_MODE = 100, MAX_MODES = 512 };
static HMENU mode_menu;
static DEVMODEW modes[MAX_MODES];
static UINT mode_count;
static WCHAR menu_device[CCHDEVICENAME];
static WCHAR changed_device[CCHDEVICENAME];
static DEVMODEW original_mode;
static BITMAPINFO image_info;
static BYTE *image;
static IWICImagingFactory *factory;

static void load_image(HWND window, const WCHAR *path)
{
    IWICBitmapDecoder *decoder = NULL;
    IWICBitmapFrameDecode *frame = NULL;
    IWICFormatConverter *converter = NULL;
    UINT width = 0, height = 0, bytes;
    BYTE *pixels = NULL;
    HRESULT status;

    status = IWICImagingFactory_CreateDecoderFromFilename(factory, path, NULL,
        GENERIC_READ, WICDecodeMetadataCacheOnDemand, &decoder);
    if (SUCCEEDED(status)) status = IWICBitmapDecoder_GetFrame(decoder, 0, &frame);
    if (SUCCEEDED(status)) status = IWICBitmapFrameDecode_GetSize(frame, &width, &height);
    if (SUCCEEDED(status) && (!width || !height || (uint64_t)width * height > UINT_MAX / 4))
        status = HRESULT_FROM_WIN32(ERROR_ARITHMETIC_OVERFLOW);
    if (SUCCEEDED(status)) status = IWICImagingFactory_CreateFormatConverter(factory, &converter);
    if (SUCCEEDED(status)) status = IWICFormatConverter_Initialize(converter,
        (IWICBitmapSource *)frame, &GUID_WICPixelFormat32bppPBGRA,
        WICBitmapDitherTypeNone, NULL, 0, WICBitmapPaletteTypeCustom);
    if (SUCCEEDED(status)) {
        bytes = width * height * 4;
        pixels = malloc(bytes);
        status = pixels ? IWICFormatConverter_CopyPixels(converter, NULL, width * 4, bytes, pixels)
                        : E_OUTOFMEMORY;
    }
    if (converter) IWICFormatConverter_Release(converter);
    if (frame) IWICBitmapFrameDecode_Release(frame);
    if (decoder) IWICBitmapDecoder_Release(decoder);
    if (FAILED(status)) {
        WCHAR message[100];
        free(pixels);
        swprintf_s(message, ARRAYSIZE(message), L"Nie udało się otworzyć obrazu (0x%08lX).",
            (unsigned long)status);
        MessageBoxW(window, message, L"IMGVIEW", MB_OK | MB_ICONERROR);
        return;
    }
    free(image);
    image = pixels;
    image_info.bmiHeader.biSize = sizeof image_info.bmiHeader;
    image_info.bmiHeader.biWidth = (LONG)width;
    image_info.bmiHeader.biHeight = -(LONG)height;
    image_info.bmiHeader.biPlanes = 1;
    image_info.bmiHeader.biBitCount = 32;
    image_info.bmiHeader.biCompression = BI_RGB;
    SetWindowTextW(window, path);
    InvalidateRect(window, NULL, FALSE);
}

static void open_image(HWND window)
{
    WCHAR path[32768] = L"";
    OPENFILENAMEW dialog = { 0 };
    dialog.lStructSize = sizeof dialog;
    dialog.hwndOwner = window;
    dialog.lpstrFile = path;
    dialog.nMaxFile = ARRAYSIZE(path);
    dialog.lpstrFilter = L"Obrazy\0*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico\0Wszystkie pliki\0*.*\0";
    dialog.Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR;
    if (GetOpenFileNameW(&dialog)) load_image(window, path);
}

static void paint_image(HWND window)
{
    PAINTSTRUCT paint;
    RECT area;
    HDC dc = BeginPaint(window, &paint);
    GetClientRect(window, &area);
    FillRect(dc, &paint.rcPaint, GetStockObject(BLACK_BRUSH));
    if (image && area.right && area.bottom) {
        int source_width = image_info.bmiHeader.biWidth, source_height = -image_info.bmiHeader.biHeight;
        int width = area.right, height = area.bottom;
        if ((int64_t)width * source_height > (int64_t)height * source_width)
            width = MulDiv(height, source_width, source_height);
        else
            height = MulDiv(width, source_height, source_width);
        if (!width) width = 1;
        if (!height) height = 1;
        SetStretchBltMode(dc, HALFTONE);
        SetBrushOrgEx(dc, 0, 0, NULL);
        StretchDIBits(dc, (area.right - width) / 2, (area.bottom - height) / 2,
            width, height, 0, 0, source_width, source_height, image, &image_info,
            DIB_RGB_COLORS, SRCCOPY);
    }
    EndPaint(window, &paint);
}

static BOOL read_mode(const WCHAR *device, DWORD index, DEVMODEW *mode)
{
    ZeroMemory(mode, sizeof *mode);
    mode->dmSize = sizeof *mode;
    if (!EnumDisplaySettingsExW(device, index, mode, 0)) return FALSE;
    mode->dmFields &= DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL |
        DM_DISPLAYFREQUENCY | DM_DISPLAYFLAGS;
    return TRUE;
}

static BOOL same_mode(const DEVMODEW *a, const DEVMODEW *b)
{
    return a->dmPelsWidth == b->dmPelsWidth && a->dmPelsHeight == b->dmPelsHeight &&
        a->dmBitsPerPel == b->dmBitsPerPel && a->dmDisplayFrequency == b->dmDisplayFrequency &&
        a->dmDisplayFlags == b->dmDisplayFlags;
}

static void populate_modes(HWND window)
{
    struct {
        DWORD width, height;
        HMENU menu;
    } resolutions[MAX_MODES];
    MONITORINFOEXW monitor = { 0 };
    DEVMODEW current, candidate;
    DWORD index;
    unsigned resolution_count = 0;

    while (GetMenuItemCount(mode_menu) > 0) DeleteMenu(mode_menu, 0, MF_BYPOSITION);
    AppendMenuW(mode_menu, MF_STRING | (changed_device[0] ? 0 : MF_GRAYED),
        CMD_RESTORE, L"Przywróć tryb pulpitu");
    AppendMenuW(mode_menu, MF_SEPARATOR, 0, NULL);
    mode_count = 0;
    monitor.cbSize = sizeof monitor;
    if (GetMonitorInfoW(MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST),
        (MONITORINFO *)&monitor) && read_mode(monitor.szDevice, ENUM_CURRENT_SETTINGS, &current)) {
        lstrcpyW(menu_device, monitor.szDevice);
        for (index = 0; mode_count < MAX_MODES && read_mode(menu_device, index, &candidate); index++) {
            WCHAR label[64];
            unsigned group;
            for (group = 0; group < resolution_count; group++)
                if (resolutions[group].width == candidate.dmPelsWidth &&
                    resolutions[group].height == candidate.dmPelsHeight) break;
            if (group == resolution_count) {
                HMENU submenu = CreatePopupMenu();
                if (!submenu) break;
                swprintf_s(label, ARRAYSIZE(label), L"%lu × %lu", candidate.dmPelsWidth,
                    candidate.dmPelsHeight);
                if (!AppendMenuW(mode_menu, MF_POPUP, (UINT_PTR)submenu, label)) {
                    DestroyMenu(submenu);
                    break;
                }
                resolutions[group].menu = submenu;
                resolutions[group].width = candidate.dmPelsWidth;
                resolutions[group].height = candidate.dmPelsHeight;
                resolution_count++;
            }
            swprintf_s(label, ARRAYSIZE(label), L"%lu bpp, %lu Hz%s", candidate.dmBitsPerPel,
                candidate.dmDisplayFrequency,
                (candidate.dmDisplayFlags & DM_INTERLACED) ? L" (przeplot)" : L"");
            if (AppendMenuW(resolutions[group].menu, MF_STRING |
                (same_mode(&current, &candidate) ? MF_CHECKED : 0), CMD_MODE + mode_count, label))
                modes[mode_count++] = candidate;
        }
    }
    if (!mode_count) AppendMenuW(mode_menu, MF_STRING | MF_GRAYED, 0, L"Brak dostępnych trybów");
}

static BOOL restore_mode(HWND window)
{
    if (!changed_device[0]) return TRUE;
    if (ChangeDisplaySettingsExW(changed_device, &original_mode, NULL, CDS_FULLSCREEN, NULL)
        != DISP_CHANGE_SUCCESSFUL) {
        MessageBoxW(window, L"Nie udało się przywrócić trybu pulpitu.", L"IMGVIEW",
            MB_OK | MB_ICONERROR);
        return FALSE;
    }
    changed_device[0] = 0;
    return TRUE;
}

static void change_mode(HWND window, UINT index)
{
    DEVMODEW current;
    LONG result;
    if (!read_mode(menu_device, ENUM_CURRENT_SETTINGS, &current) || same_mode(&current, &modes[index]))
        return;
    if (changed_device[0] && lstrcmpiW(changed_device, menu_device) && !restore_mode(window)) return;
    result = ChangeDisplaySettingsExW(menu_device, &modes[index], NULL, CDS_TEST, NULL);
    if (result == DISP_CHANGE_SUCCESSFUL)
        result = ChangeDisplaySettingsExW(menu_device, &modes[index], NULL, CDS_FULLSCREEN, NULL);
    if (result != DISP_CHANGE_SUCCESSFUL) {
        MessageBoxW(window, L"Sterownik odrzucił wybrany tryb.", L"IMGVIEW", MB_OK | MB_ICONERROR);
        return;
    }
    if (!changed_device[0]) {
        lstrcpyW(changed_device, menu_device);
        original_mode = current;
    }
}

static LRESULT CALLBACK window_proc(HWND window, UINT message, WPARAM wparam, LPARAM lparam)
{
    switch (message) {
    case WM_PAINT:
        paint_image(window);
        return 0;
    case WM_SIZE:
    case WM_DISPLAYCHANGE:
        InvalidateRect(window, NULL, FALSE);
        return 0;
    case WM_DPICHANGED: {
        const RECT *area = (const RECT *)lparam;
        SetWindowPos(window, NULL, area->left, area->top, area->right - area->left,
            area->bottom - area->top, SWP_NOZORDER | SWP_NOACTIVATE);
        return 0;
    }
    case WM_INITMENUPOPUP:
        if ((HMENU)wparam == mode_menu) populate_modes(window);
        return 0;
    case WM_COMMAND: {
        UINT command = LOWORD(wparam);
        if (command == CMD_OPEN) open_image(window);
        else if (command == CMD_RESTORE) restore_mode(window);
        else if (command == CMD_EXIT) SendMessageW(window, WM_CLOSE, 0, 0);
        else if (command >= CMD_MODE && command - CMD_MODE < mode_count)
            change_mode(window, command - CMD_MODE);
        return 0;
    }
    case WM_KEYDOWN:
        if (wparam == VK_ESCAPE) SendMessageW(window, WM_CLOSE, 0, 0);
        if (wparam == 'O' && (GetKeyState(VK_CONTROL) < 0)) open_image(window);
        return 0;
    case WM_CLOSE:
        restore_mode(window);
        DestroyWindow(window);
        return 0;
    case WM_DESTROY:
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(window, message, wparam, lparam);
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, LPWSTR command, int show)
{
    WNDCLASSW type = { 0 };
    HMENU menu, file_menu;
    HWND window = NULL;
    int result = 1, argc;
    WCHAR **argv;
    MSG message;
    (void)previous;
    (void)command;
    (void)show;

    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    if (FAILED(CoInitializeEx(NULL, COINIT_APARTMENTTHREADED))) return 1;
    if (FAILED(CoCreateInstance(&CLSID_WICImagingFactory, NULL, CLSCTX_INPROC_SERVER,
        &IID_IWICImagingFactory, (void **)&factory))) {
        MessageBoxW(NULL, L"Nie udało się uruchomić dekodera obrazów WIC.", L"IMGVIEW", MB_OK | MB_ICONERROR);
        CoUninitialize();
        return 1;
    }

    type.lpfnWndProc = window_proc;
    type.hInstance = instance;
    type.hCursor = LoadCursorW(NULL, MAKEINTRESOURCEW(32512));
    type.lpszClassName = L"ImgViewWindow";
    menu = CreateMenu();
    file_menu = CreatePopupMenu();
    mode_menu = CreatePopupMenu();
    AppendMenuW(file_menu, MF_STRING, CMD_OPEN, L"&Otwórz…\tCtrl+O");
    AppendMenuW(file_menu, MF_STRING, CMD_EXIT, L"Za&kończ\tEsc");
    AppendMenuW(menu, MF_POPUP, (UINT_PTR)file_menu, L"&Plik");
    AppendMenuW(menu, MF_POPUP, (UINT_PTR)mode_menu, L"&Tryb ekranu");
    if (RegisterClassW(&type))
        window = CreateWindowExW(0, type.lpszClassName, L"IMGVIEW", WS_OVERLAPPEDWINDOW,
            CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, NULL, menu, instance, NULL);
    if (window) {
        ShowWindow(window, SW_SHOWMAXIMIZED);
        argv = CommandLineToArgvW(GetCommandLineW(), &argc);
        if (argv && argc > 1) load_image(window, argv[1]);
        LocalFree(argv);
        while ((result = GetMessageW(&message, NULL, 0, 0)) > 0) {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    } else {
        DestroyMenu(menu);
    }
    free(image);
    IWICImagingFactory_Release(factory);
    CoUninitialize();
    return result != 0;
}
