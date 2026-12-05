/* Przegladarka plikow dla programow TUI. Patrz tuifiles.h. Open Watcom, -0 -ms. */
#include <string.h>
#include <ctype.h>
#include <dos.h>
#include <direct.h>
#include "tuifiles.h"

static void add_entry(tuifb_t *fb, const char *name, int kind)
{
    int i = fb->count, k;
    if (fb->count >= TUIFB_MAX) return;
    while (i > 0 && (fb->kind[i - 1] < kind || (fb->kind[i - 1] == kind && strcmp(fb->name[i - 1], name) > 0))) i--;
    for (k = fb->count; k > i; k--) { strcpy(fb->name[k], fb->name[k - 1]); fb->kind[k] = fb->kind[k - 1]; }
    strncpy(fb->name[i], name, 13); fb->name[i][13] = 0; fb->kind[i] = (unsigned char)kind;
    fb->count++;
}

void tuifb_scan(tuifb_t *fb, const char *masks)
{
    struct find_t f;
    unsigned r;
    char mask[16];
    fb->count = 0;
    if (!_getdcwd(0, fb->cwd, sizeof(fb->cwd))) strcpy(fb->cwd, "?");
    if (strlen(fb->cwd) > 3) add_entry(fb, "..", TUIFB_UP);
    r = _dos_findfirst("*.*", _A_SUBDIR, &f);
    while (r == 0) { if ((f.attrib & _A_SUBDIR) && f.name[0] != '.') add_entry(fb, f.name, TUIFB_DIR); r = _dos_findnext(&f); }
    while (masks && *masks) {
        int n = 0;
        while (*masks && *masks != ';' && n < 15) mask[n++] = *masks++;
        mask[n] = 0;
        if (*masks == ';') masks++;
        if (!n) continue;
        r = _dos_findfirst(mask, _A_NORMAL, &f);
        while (r == 0) { add_entry(fb, f.name, TUIFB_FILE); r = _dos_findnext(&f); }
    }
}

const char *tuifb_label(const tuifb_t *fb, int index, char *buf)
{
    if (fb->kind[index] == TUIFB_FILE) return fb->name[index];
    buf[0] = '[';
    strcpy(buf + 1, fb->name[index]);
    strcat(buf, "]");
    return buf;
}

int tuifb_enter(tuifb_t *fb, int index, const char *masks)
{
    char from[14];
    int i, sel = 0;
    const char *slash = strrchr(fb->cwd, '\\');
    from[0] = 0;
    if (fb->kind[index] == TUIFB_UP && slash) { strncpy(from, slash + 1, 13); from[13] = 0; }
    if (chdir(fb->name[index])) { strcpy(fb->status, "Blad zmiany katalogu"); return -1; }
    fb->status[0] = 0;
    tuifb_scan(fb, masks);
    if (from[0]) for (i = 0; i < fb->count; i++) if (fb->kind[i] == TUIFB_DIR && !stricmp(fb->name[i], from)) { sel = i; break; }
    return sel;
}

int tuifb_open_arg(tuifb_t *fb, const char *arg, const char *masks)
{
    const char *base = arg, *p;
    int i;
    for (p = arg; *p; p++) if (*p == '\\' || *p == ':') base = p + 1;
    if (base != arg) {
        char dirpart[80];
        unsigned n = (unsigned)(base - arg), total;
        if (n >= sizeof(dirpart)) n = sizeof(dirpart) - 1;
        memcpy(dirpart, arg, n); dirpart[n] = 0;
        if (n >= 2 && dirpart[1] == ':') { _dos_setdrive((unsigned)(toupper(dirpart[0]) - 'A' + 1), &total); memmove(dirpart, dirpart + 2, n - 1); n -= 2; }
        if (n > 1 && dirpart[n - 1] == '\\') dirpart[n - 1] = 0;
        if (dirpart[0]) chdir(dirpart);
    }
    tuifb_scan(fb, masks);
    for (i = 0; i < fb->count; i++) if (fb->kind[i] == TUIFB_FILE && !stricmp(fb->name[i], base)) return i;
    add_entry(fb, base, TUIFB_FILE);
    for (i = 0; i < fb->count; i++) if (fb->kind[i] == TUIFB_FILE && !stricmp(fb->name[i], base)) return i;
    return 0;
}
