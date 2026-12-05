# CGADEMO.COM - demo trybow graficznych IBM CGA (8088; GNU as, .arch i8086).
#
# Pokazuje po kolei (kazdy ekran ok. 2 s, czas z licznika tikow BIOS):
#   1. tryb 4 (320x200), paleta 1 (cyjan, magenta, bialy) - cztery pionowe pasy, ramka, przekatna
#   2. ta sama klatka z paleta 0 + intensywnosc + niebieskie tlo (rejestr 3D9h = 11h): zielony, czerwony, brazowy
#   3. paleta 1 z intensywnoscia (3D9h = 30h, domyslna BIOS-u)
#   4. tryb 5: bit czarno-bialy rejestru trybu 3D8h = 0Eh (cyjan, czerwony, bialy)
#   5. tryb 6 (640x200): ramka, siatka, przekatna i pasy
#   6. powrot do tekstu 80x25 i napis "CGA OK"
# Tryby ustawia BIOS (INT 10h AH=0), rysowanie idzie prosto do VRAM pod B800:0000 z przeplotem linii 0000h/2000h.
        .intel_syntax noprefix
        .code16
        .arch i8086
        .text
        .globl _start

_start:
        mov     ax, 0xB800
        mov     es, ax

        # ---- 1. tryb 4, paleta 1 ----
        mov     ax, 4
        int     0x10
        mov     dx, 0x3D9
        mov     al, 0x20
        out     dx, al
        call    clear
        call    bars320
        call    frame320
        mov     ax, 36
        call    wait

        # ---- 2. paleta 0, intensywnosc, niebieskie tlo ----
        mov     dx, 0x3D9
        mov     al, 0x11
        out     dx, al
        mov     ax, 36
        call    wait

        # ---- 3. paleta 1 z intensywnoscia ----
        mov     dx, 0x3D9
        mov     al, 0x30
        out     dx, al
        mov     ax, 36
        call    wait

        # ---- 4. tryb czarno-bialy (mode 5) ----
        mov     dx, 0x3D9
        mov     al, 0x00
        out     dx, al
        mov     dx, 0x3D8
        mov     al, 0x0E
        out     dx, al
        mov     ax, 36
        call    wait

        # ---- 5. tryb 6, 640x200 ----
        mov     ax, 6
        int     0x10
        call    clear
        call    pattern640
        mov     ax, 36
        call    wait

        # ---- 6. tekst ----
        mov     ax, 3
        int     0x10
        mov     dx, offset msg
        mov     ah, 9
        int     0x21
        mov     ax, 0x4C00
        int     0x21

# clear: zeruje 16 KiB VRAM (ES = B800h)
clear:
        xor     di, di
        mov     cx, 0x2000
        xor     ax, ax
        cld
        rep     stosw
        ret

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

# row_offset: AX = y -> DI = adres poczatku linii y (przeplot: (y&1)*2000h + (y>>1)*80). Niszczy AX, CX, DX.
row_offset:
        mov     di, ax
        and     di, 1
        mov     cl, 13
        shl     di, cl
        shr     ax, 1
        mov     dx, 80
        mul     dx
        add     di, ax
        ret

# bars320: cztery pionowe pasy po 80 pikseli (indeksy 0, 1, 2, 3) na calej wysokosci
bars320:
        xor     bx, bx
1:      mov     ax, bx
        call    row_offset
        cld
        mov     al, 0x00
        mov     cx, 20
        rep     stosb
        mov     al, 0x55
        mov     cx, 20
        rep     stosb
        mov     al, 0xAA
        mov     cx, 20
        rep     stosb
        mov     al, 0xFF
        mov     cx, 20
        rep     stosb
        inc     bx
        cmp     bx, 200
        jb      1b
        ret

# plot320: CX = x (0..319), DX = y (0..199), BL = kolor 0..3. Zachowuje SI i BL, niszczy AX, CX, DX, DI, BH.
plot320:
        mov     di, dx
        and     di, 1
        push    cx
        mov     cl, 13
        shl     di, cl
        pop     cx
        mov     ax, dx
        shr     ax, 1                   # y >> 1
        push    ax
        push    cx
        mov     cl, 6
        shl     ax, cl                  # *64
        pop     cx
        add     di, ax
        pop     ax
        push    cx
        mov     cl, 4
        shl     ax, cl                  # *16  (razem *80)
        pop     cx
        add     di, ax
        mov     ax, cx
        shr     ax, 1
        shr     ax, 1                   # x / 4
        add     di, ax
        and     cx, 3                   # piksel w bajcie (0 = najstarsze bity)
        mov     ah, 3
        sub     ah, cl
        shl     ah, 1                   # przesuniecie = 2 * (3 - piksel)
        mov     cl, ah
        mov     al, bl
        shl     al, cl                  # kolor na pozycji piksela
        mov     ah, 3
        shl     ah, cl
        not     ah                      # maska bez pola piksela
        mov     bh, es:[di]
        and     bh, ah
        or      bh, al
        mov     es:[di], bh
        ret

# frame320: ramka (kolor 3) przy krawedziach i przekatna (kolor 2)
frame320:
        xor     si, si
1:      mov     cx, si
        xor     dx, dx
        mov     bl, 3
        call    plot320
        mov     cx, si
        mov     dx, 199
        mov     bl, 3
        call    plot320
        inc     si
        cmp     si, 320
        jb      1b
        xor     si, si
2:      xor     cx, cx
        mov     dx, si
        mov     bl, 3
        call    plot320
        mov     cx, 319
        mov     dx, si
        mov     bl, 3
        call    plot320
        inc     si
        cmp     si, 200
        jb      2b
        xor     si, si
3:      mov     cx, si                  # x = 1,5 * y
        mov     ax, si
        shr     ax, 1
        add     cx, ax
        mov     dx, si
        mov     bl, 2
        call    plot320
        inc     si
        cmp     si, 200
        jb      3b
        ret

# plot640: CX = x (0..639), DX = y (0..199), BL = 1 zapal / 0 zgas. Zachowuje SI i BL, niszczy AX, CX, DX, DI, BH.
plot640:
        mov     di, dx
        and     di, 1
        push    cx
        mov     cl, 13
        shl     di, cl
        pop     cx
        mov     ax, dx
        shr     ax, 1
        push    ax
        push    cx
        mov     cl, 6
        shl     ax, cl
        pop     cx
        add     di, ax
        pop     ax
        push    cx
        mov     cl, 4
        shl     ax, cl
        pop     cx
        add     di, ax                  # bank + (y>>1)*80
        mov     ax, cx
        push    cx
        mov     cl, 3
        shr     ax, cl                  # x / 8
        pop     cx
        add     di, ax
        and     cx, 7
        mov     al, 0x80
        shr     al, cl                  # maska piksela (bit 7 = pierwszy)
        mov     bh, es:[di]
        test    bl, bl
        jz      1f
        or      bh, al
        jmp     2f
1:      not     al
        and     bh, al
2:      mov     es:[di], bh
        ret

# pattern640: ramka, siatka, pasy pionowe (wypelnione co 2 piksele) i przekatna
pattern640:
        mov     bl, 1
        xor     si, si
1:      mov     cx, si                  # gora i dol
        xor     dx, dx
        call    plot640
        mov     cx, si
        mov     dx, 199
        call    plot640
        mov     cx, si                  # linie poziome co 50 wierszy
        mov     dx, 50
        call    plot640
        mov     cx, si
        mov     dx, 100
        call    plot640
        mov     cx, si
        mov     dx, 150
        call    plot640
        inc     si
        cmp     si, 640
        jb      1b
        xor     si, si
2:      xor     cx, cx                  # lewa i prawa krawedz
        mov     dx, si
        call    plot640
        mov     cx, 639
        mov     dx, si
        call    plot640
        mov     cx, 160                 # linie pionowe w 1/4, 1/2, 3/4
        mov     dx, si
        call    plot640
        mov     cx, 320
        mov     dx, si
        call    plot640
        mov     cx, 480
        mov     dx, si
        call    plot640
        mov     cx, si                  # przekatna x = 3 * y
        shl     cx, 1
        add     cx, si
        mov     dx, si
        call    plot640
        inc     si
        cmp     si, 200
        jb      2b
        # pasy: kolumny x = 20..139, wiersze 10..40, co drugi piksel zapalony (szachownica 1x1)
        mov     si, 10
3:      mov     di, 20
4:      mov     ax, si
        add     ax, di
        test    al, 1
        jz      5f
        mov     cx, di
        mov     dx, si
        mov     bl, 1
        push    si
        push    di
        call    plot640
        pop     di
        pop     si
5:      inc     di
        cmp     di, 140
        jb      4b
        inc     si
        cmp     si, 40
        jb      3b
        ret

msg:    .ascii "CGA OK\r\n$"
