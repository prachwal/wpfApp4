# VGADEMO.COM - demo karty VGA (GNU as, .arch i8086; tylko instrukcje 8086/8088).
#
# Pokazuje po kolei (kazdy ekran ok. 2 s, czas z licznika tikow BIOS 0040:006Ch):
#   1. tryb 03h (tekst 80x25, znaki 9x16): 16 pasow tla (atrybuty 00h..F0h, bez migania) i kolorowy napis
#   2. tryb 12h (640x480x16): 16 poziomych pasow kolorow, zapis planarny z trybem zapisu 2 (rejestr grafiki 5)
#   3. tryb 13h (320x200x256): paleta z DAC (3C8h/3C9h), gorna czesc gradient, dolna 8 pionowych pasow
#   4. powrot do tekstu 03h i napis "VGA OK"
# Tryby ustawia BIOS (INT 10h). Mode X, split screen i pixel panning tego dema nie obejmuja.

        .intel_syntax noprefix
        .code16
        .arch i8086
        .text
        .globl _start

_start:
        # ---- 1. tekst 03h, jasne tla ----
        mov     ax, 3
        int     0x10
        mov     ax, 0x1003              # BL=0: bit 7 atrybutu = jasne tlo zamiast miganie
        xor     bx, bx
        int     0x10
        call    text_bars
        mov     ax, 36
        call    wait

        # ---- 2. tryb 12h, 640x480x16 ----
        mov     ax, 0x12
        int     0x10
        call    planar_bars
        mov     ax, 36
        call    wait

        # ---- 3. tryb 13h, 320x200x256 ----
        mov     ax, 0x13
        int     0x10
        call    set_palette
        call    draw13
        mov     ax, 36
        call    wait

        # ---- 4. tekst i koniec ----
        mov     ax, 3
        int     0x10
        mov     dx, offset msg
        mov     ah, 9
        int     0x21
        mov     ax, 0x4C00
        int     0x21

# wait: AX = liczba tikow BIOS (18,2 Hz) do odczekania
wait:
        push    cx
        push    dx
        push    es
        mov     cx, ax
        mov     ax, 0x40
        mov     es, ax
        mov     dx, es:[0x6C]
1:      mov     ax, es:[0x6C]
        sub     ax, dx
        cmp     ax, cx
        jb      1b
        pop     es
        pop     dx
        pop     cx
        ret

# text_bars: wiersze 0..15 - tlo = numer wiersza, znaki spacji; wiersz 18 - napis w kolorach 9..15 (tlo czarne)
text_bars:
        mov     ax, 0xB800
        mov     es, ax
        xor     bx, bx
1:      mov     ax, bx
        mov     cx, 160
        mul     cx
        mov     di, ax
        mov     ah, bl
        mov     cl, 4
        shl     ah, cl
        or      ah, 0x0F
        mov     al, 0x20
        mov     cx, 80
        cld
        rep     stosw
        inc     bx
        cmp     bx, 16
        jb      1b
        mov     si, offset txt1
        mov     di, 18 * 160
        mov     bl, 9
2:      lodsb
        test    al, al
        jz      4f
        mov     ah, bl
        stosw
        inc     bl
        cmp     bl, 16
        jb      2b
        mov     bl, 9
        jmp     2b
4:      ret

# planar_bars: 16 pasow po 30 wierszy (80 bajtow na wiersz). Tryb zapisu 2: bit n bajtu danych idzie do planu n.
planar_bars:
        mov     ax, 0xA000
        mov     es, ax
        mov     dx, 0x3CE
        mov     ax, 0x0205              # rejestr 5 (tryb) = 2: zapis trybu 2
        out     dx, ax
        mov     ax, 0xFF08              # rejestr 8 (maska bitow) = FFh
        out     dx, ax
        xor     di, di
        xor     bx, bx
        cld
1:      mov     al, bl                  # kolor 0..15
        mov     cx, 2400                # 30 wierszy * 80 bajtow
        rep     stosb
        inc     bx
        cmp     bx, 16
        jb      1b
        mov     ax, 0x0005              # tryb zapisu 0 z powrotem
        out     dx, ax
        ret

# set_palette: DAC 256 wpisow. R = (i>>5)*8, G = ((i>>2)&7)*8, B = (i&3)*16 (6-bitowo, 0..63)
set_palette:
        mov     dx, 0x3C8
        xor     al, al
        out     dx, al
        inc     dx                      # 3C9h
        xor     si, si
1:      mov     ax, si
        mov     cl, 5
        shr     ax, cl
        mov     cl, 3
        shl     ax, cl
        out     dx, al
        mov     ax, si
        mov     cl, 2
        shr     ax, cl
        and     ax, 7
        mov     cl, 3
        shl     ax, cl
        out     dx, al
        mov     ax, si
        and     ax, 3
        mov     cl, 4
        shl     ax, cl
        out     dx, al
        inc     si
        cmp     si, 256
        jb      1b
        ret

# draw13: wiersze 0..99 - gradient, indeks = x*205/256 (0..255); wiersze 100..199 - 8 pionowych pasow, indeks = 8 + 32*(x/40)
draw13:
        mov     ax, 0xA000
        mov     es, ax
        xor     bx, bx                  # y
1:      mov     ax, bx
        mov     cx, 320
        mul     cx
        mov     di, ax
        xor     si, si                  # x
2:      mov     ax, si
        cmp     bx, 100
        jae     3f
        mov     cx, 205
        mul     cx
        mov     al, ah
        jmp     4f
3:      mov     cl, 40
        div     cl
        mov     cl, 5
        shl     al, cl
        add     al, 8
4:      stosb
        inc     si
        cmp     si, 320
        jb      2b
        inc     bx
        cmp     bx, 200
        jb      1b
        ret

msg:    .ascii  "VGA OK\r\n$"
txt1:   .asciz  "VGA 03h TEXT 80x25 9X16"
