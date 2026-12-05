# mcgatest - MCGA video test (IBM PS/2 Model 25/30) as a bootable floppy, no DOS. GNU as, 8086 instructions only.
#
# Boot sector (7C00h) loads 8 more sectors to 7E00h with INT 13h AH=02h, then shows seven screens, advanced with INT 16h:
#   1 text 80x25 (mode 3, INT 10h)    2 CGA 320x200x4 (mode 4, INT 10h)    3 CGA 640x200x2 (mode 6, INT 10h)
#   4 MCGA mode 11h 640x480x2         5 MCGA mode 13h 320x200x256
#   6 MCGA mode 11h through INT 10h (needs the option ROM of tools/mcgabios)    7 MCGA mode 13h through INT 10h (same)
# Screens 4 and 5: modes 11h and 13h are set straight through the ports (the XT BIOS of the machine has no INT 10h for them). Register
# source: IBM PS/2 Model 25 Technical Reference (Jun 1987), "Video Subsystem" (TR page numbers 1-xx below):
#   mode 11h: memory controller index 10h (3D4h/3D5h) = 1Ah, 3D8h = 18h, 3D9h = 3Fh   (TR 1-49, 1-50, Fig. 1-50)
#   mode 13h: index 10h = 19h, 3DDh = 04h, 3D8h = 08h, 3D9h = 30h                      (TR 1-49, 1-56, Fig. 1-49)
#   DAC: 3C8h = address, then 3C9h three times R,G,B (6 bits each), auto-increment     (TR 1-56 ... 1-61)
# Graphics screens carry an ID in a fixed place: N white bars at the top left, N = screen number - 1.

        .intel_syntax noprefix
        .code16
        .arch i8086
        .text
        .globl _start

# ================= boot sector =================
_start:
        cli
        xor     ax, ax
        mov     ds, ax
        mov     es, ax
        mov     ss, ax
        mov     sp, 0x7C00
        sti
        mov     byte ptr [bootdrv], dl
        mov     si, 3                   # three tries
1:      mov     ax, 0x0208              # AH=02 read, AL=8 sectors (sectors 2-9 of track 0, head 0)
        mov     bx, 0x7E00
        mov     cx, 0x0002              # cylinder 0, sector 2
        xor     dh, dh
        mov     dl, byte ptr [bootdrv]
        int     0x13
        jc      2f
        jmp     main
2:      xor     ah, ah                  # reset the controller and retry
        mov     dl, byte ptr [bootdrv]
        int     0x13
        dec     si
        jnz     1b
        mov     si, offset s_diskerr
3:      lodsb
        or      al, al
        jz      4f
        mov     ah, 0x0E
        mov     bx, 7
        int     0x10
        jmp     3b
4:      jmp     4b

bootdrv: .byte  0
s_diskerr: .asciz "MCGATEST: disk read error"

        .org    510
        .word   0xAA55

# ================= main (7E00h) =================
main:
        xor     ax, ax
        mov     word ptr [cur], ax
show:
        mov     bx, word ptr [cur]
        shl     bx, 1
        call    word ptr [bx + offset scrtab]
        xor     ah, ah
        int     0x16                    # wait for a key
        cmp     al, '1'
        jb      nxt
        cmp     al, '7'
        ja      nxt
        sub     al, '1'                 # keys 1-7 jump to a screen
        xor     ah, ah
        mov     word ptr [cur], ax
        jmp     show
nxt:    mov     ax, word ptr [cur]
        inc     ax
        cmp     ax, 7
        jb      1f
        xor     ax, ax
1:      mov     word ptr [cur], ax
        jmp     show

# restore: back to the state a BIOS mode set expects: 3DDh = 0 (no 256 colours), index 10h = 18h (modes 0-3, TR Fig. 1-49),
# DAC addresses 0-15 = Figure 1-51 compatibility palette, the rest zero.
restore:
        mov     dx, 0x3DD
        xor     al, al
        out     dx, al
        mov     dx, 0x3D4
        mov     al, 0x10
        out     dx, al
        inc     dx
        mov     al, 0x18
        out     dx, al
        mov     dx, 0x3C8
        xor     al, al
        out     dx, al
        inc     dx
        mov     si, offset pal16
        mov     cx, 48
1:      lodsb
        out     dx, al
        loop    1b
        mov     cx, 720
        xor     al, al
2:      out     dx, al
        loop    2b
        ret

# ================= screen 1: text 80x25 =================
scr_text:
        call    restore
        mov     ax, 3
        int     0x10
        mov     dx, 0x3D8
        mov     al, 0x09                # 80 columns, video on, blink off: attribute bit 7 = bright background (TR 1-54)
        out     dx, al
        mov     ax, 0xB800
        mov     es, ax
        xor     di, di
        mov     si, offset s_t1
        mov     ah, 0x0F
        call    print
        mov     di, 160
        mov     si, offset s_t2
        mov     ah, 0x07
        call    print
        mov     di, 320
        mov     si, offset s_t3
        call    print
        mov     di, 5 * 160 + 4         # rows 5-20: 16 foreground colours, attribute = colour
        xor     bx, bx
1:      push    di
        mov     ah, bl
        mov     si, offset s_fg
        call    print
        mov     al, bl
        cmp     al, 10
        jb      2f
        add     al, 7
2:      add     al, '0'
        mov     ah, bl
        stosw
        pop     di
        add     di, 160
        inc     bx
        cmp     bx, 16
        jb      1b
        mov     di, 22 * 160 + 4        # row 22: 16 background colours (blank cells, attribute = colour << 4)
        mov     si, offset s_bg
        mov     ah, 0x07
        call    print
        mov     di, 23 * 160 + 4
        xor     bx, bx
3:      mov     cl, 4
        mov     ah, bl
        shl     ah, cl
        mov     al, ' '
        mov     cx, 4
        rep     stosw
        inc     bx
        cmp     bx, 16
        jb      3b
        ret

# print: DS:SI zero-terminated string -> ES:DI, attribute in AH
print:  lodsb
        or      al, al
        jz      1f
        stosw
        jmp     print
1:      ret

# ================= screens 2-4: 1 bit / 2 bit picture =================
scr_cga4:
        call    restore
        mov     ax, 4                   # INT 10h mode 4: 3D8h bit 1 (TR 1-54)
        int     0x10
        mov     si, offset p_cga4
        call    setp
        jmp     draw1

scr_cga6:
        call    restore
        mov     ax, 6                   # INT 10h mode 6: 3D8h bit 4 (TR 1-54)
        int     0x10
        mov     dx, 0x3D8               # the CGA BIOS writes 1Eh: 3D8h bit 2 is B&W on the MCGA, foreground would be palette address 07h
        mov     al, 0x18                # (grey, TR 1-54). TR Fig. 1-49 column 6: 3D8h = 18h, so the foreground is the 3D9h colour (white)
        out     dx, al
        mov     si, offset p_cga6
        call    setp
        jmp     draw1

scr_m11:
        call    restore
        mov     ax, 6                   # BIOS first (B8000h cleared); its 6845 values are not valid for the MCGA monitor
        int     0x10
        mov     si, offset t_m11        # TR Figure 1-49 column "11": 480 lines, negative vertical sync (index 12h = 04h)
        call    crtc
        mov     dx, 0x3D4               # TR 1-49 Fig. 1-50: index 10h = 1Ah (bit 1 = mode 11)
        mov     al, 0x10
        out     dx, al
        inc     dx
        mov     al, 0x1A
        out     dx, al
        mov     dx, 0x3D8               # 3D8h = 18h (graphics, mode 6 bit, video on)
        mov     al, 0x18
        out     dx, al
        inc     dx                      # 3D9h = 3Fh: border/foreground palette address 0Fh = white (TR 1-55)
        mov     al, 0x3F
        out     dx, al
        mov     si, offset p_m11
        call    setp
        call    draw1
        # geometry markers: a one-line row at 0 (frame), 239 and 479 (frame), a one-pixel column at 0 (frame), 319 and 639 (frame)
        mov     ax, 0xA000
        mov     es, ax
        mov     di, 80 * 239            # line 239: 80 bytes of 0xFF
        mov     cx, 80
        mov     al, 0xFF
        rep     stosb
        mov     di, 39                  # column 319 = bit 0 of byte 39, on all 480 lines
        mov     cx, 480
1:      or      byte ptr es:[di], 1
        add     di, 80
        loop    1b
        ret

# crtc: SI -> pairs (index, value) for 3D4h/3D5h, ended by index FFh
crtc:   cld
1:      lodsb
        cmp     al, 0xFF
        je      2f
        mov     ah, al
        lodsb
        xchg    ah, al                  # AL = index, AH = value
        mov     dx, 0x3D4
        out     dx, al
        inc     dx
        mov     al, ah
        out     dx, al
        jmp     1b
2:      ret

# setp: SI -> 8 words (segment, height, interleaved, kind, bars, left byte, right byte, words to clear) -> variables
setp:   push    ds
        pop     es
        mov     di, offset vSeg
        mov     cx, 8
        cld
        rep     movsw
        ret

# rowaddr: BX = y -> DI = offset of the row. Linear 80 B/row, or CGA interleaved (odd rows 2000h higher, TR Fig. 1-25).
rowaddr:
        mov     ax, bx
        cmp     word ptr [vCga], 0
        jne     1f
        mov     cx, 80
        mul     cx
        mov     di, ax
        ret
1:      shr     ax, 1
        mov     cx, 80
        mul     cx
        mov     di, ax
        test    bl, 1
        jz      2f
        add     di, 0x2000
2:      ret

# draw1: frame 2 px wide on the picture edges, N ID bars at rows 4-11, board in rows 16..H-9 and bytes 1-78.
# kind 0: checkerboard of 8x8 squares (1 bit/PEL); kind 1: four vertical bands, colours 0,1,2,3 left to right (2 bits/PEL).
draw1:
        cld
        mov     ax, word ptr [vSeg]
        mov     es, ax
        xor     di, di
        mov     cx, word ptr [vClr]
        xor     ax, ax
        rep     stosw
        xor     bx, bx
row:    call    rowaddr
        cmp     bx, 2
        jb      full
        mov     ax, word ptr [vH]
        sub     ax, 2
        cmp     bx, ax
        jae     full
        mov     al, byte ptr [vFl]
        mov     es:[di], al
        mov     al, byte ptr [vFr]
        mov     es:[di + 79], al
        cmp     bx, 4
        jb      nobars
        cmp     bx, 12
        jae     nobars
        push    di
        add     di, 2
        mov     cx, word ptr [vBars]
1:      mov     ax, -1
        stosw
        add     di, 2
        loop    1b
        pop     di
nobars: cmp     bx, 16
        jb      next
        mov     ax, word ptr [vH]
        sub     ax, 8
        cmp     bx, ax
        jae     next
        mov     dx, bx                  # checker phase = (y / 8) & 1
        mov     cl, 3
        shr     dx, cl
        and     dx, 1
        inc     di
        mov     si, 1                   # byte column 1..78
col:    mov     ax, si
        cmp     word ptr [vKind], 0
        jne     band
        xor     ax, dx
        and     al, 1
        neg     al                      # 0 or FFh: 8 pixels off / on
        jmp     put
band:   mov     cl, 20
        div     cl                      # AL = band 0..3
        mov     cl, 0x55
        mul     cl                      # AL = colour * 55h: four equal 2-bit pixels
put:    stosb
        inc     si
        cmp     si, 79
        jb      col
        jmp     next
full:   mov     cx, 80
        mov     al, 0xFF
        rep     stosb
next:   inc     bx
        cmp     bx, word ptr [vH]
        jb      row
        ret

# ================= screen 5: MCGA mode 13h =================
scr_m13:
        call    restore
        mov     ax, 4                   # BIOS first (B8000h cleared)
        int     0x10
        mov     si, offset t_400        # TR Figure 1-49 column "13": 400 lines (449 in all), positive vertical sync
        call    crtc
        mov     dx, 0x3D4               # TR 1-49 Fig. 1-49: index 10h = 19h (bit 0 = mode 13)
        mov     al, 0x10
        out     dx, al
        inc     dx
        mov     al, 0x19
        out     dx, al
        mov     dx, 0x3DD               # TR 1-49, 1-56: bit 2 of the extended mode control must be set too
        mov     al, 0x04
        out     dx, al
        mov     dx, 0x3D8               # 3D8h = 08h, 3D9h = 30h (Figure 1-49)
        mov     al, 0x08
        out     dx, al
        inc     dx
        mov     al, 0x30
        out     dx, al
        # palette gradient: R = (i>>5)*9, G = ((i>>2)&7)*9, B = (i&3)*21 (0..63; i = 255 is white)
        mov     dx, 0x3C8
        xor     al, al
        out     dx, al
        inc     dx
        xor     si, si
1:      mov     ax, si
        mov     bl, al
        mov     cl, 5
        shr     al, cl
        mov     ah, 9
        mul     ah
        out     dx, al
        mov     al, bl
        mov     cl, 2
        shr     al, cl
        and     al, 7
        mov     ah, 9
        mul     ah
        out     dx, al
        mov     al, bl
        and     al, 3
        mov     ah, 21
        mul     ah
        out     dx, al
        inc     si
        cmp     si, 256
        jb      1b
        mov     ax, 0xA000              # TR Fig. 1-29: one byte per PEL, 320 per row
        mov     es, ax
        cld
        xor     di, di
        mov     cx, 32000
        xor     ax, ax
        rep     stosw
        mov     si, offset rtab13
        mov     cx, 8
        call    rects13
        xor     si, si                  # 16 x 16 grid, cell = index gy*16+gx, 15x10 px at (32+16gx, 12+11gy)
2:      xor     bx, bx
3:      mov     ax, bx
        mov     cl, 4
        shl     ax, cl
        add     ax, 32
        mov     word ptr [rx], ax
        mov     ax, si
        mov     cl, 11
        mul     cl
        add     ax, 12
        mov     word ptr [ry], ax
        mov     word ptr [rw], 15
        mov     word ptr [rh], 10
        mov     ax, si
        mov     cl, 4
        shl     ax, cl
        add     ax, bx
        mov     word ptr [rc], ax
        call    rect13
        inc     bx
        cmp     bx, 16
        jb      3b
        inc     si
        cmp     si, 16
        jb      2b
        ret

# rects13: SI -> CX records of 5 words (x, y, w, h, colour)
rects13:
        lodsw
        mov     word ptr [rx], ax
        lodsw
        mov     word ptr [ry], ax
        lodsw
        mov     word ptr [rw], ax
        lodsw
        mov     word ptr [rh], ax
        lodsw
        mov     word ptr [rc], ax
        push    cx
        push    si
        call    rect13
        pop     si
        pop     cx
        loop    rects13
        ret

# rect13: filled rectangle in the 320-byte-per-row buffer at ES
rect13:
        mov     ax, word ptr [ry]
        mov     cx, 320
        mul     cx
        add     ax, word ptr [rx]
        mov     di, ax
        mov     dx, word ptr [rh]
1:      mov     cx, word ptr [rw]
        mov     al, byte ptr [rc]
        push    di
        rep     stosb
        pop     di
        add     di, 320
        dec     dx
        jnz     1b
        ret

# ================= screens 6 and 7: modes 11h and 13h through INT 10h of the option ROM (tools/mcgabios) =================
# Pixels by INT 10h AH=0Ch only. Same picture rules as screens 4 and 5: N white bars at the top left (N = screen number - 1), frame.
        .macro BOX x, y, w, h, c
        mov     word ptr [rx], \x
        mov     word ptr [ry], \y
        mov     word ptr [rw], \w
        mov     word ptr [rh], \h
        mov     word ptr [rc], \c
        call    box
        .endm

scr_i11:
        call    restore
        mov     ax, 0x0011              # INT 10h AX=0011h: the option ROM sets TR Fig. 1-49/1-50 column 11
        int     0x10
        BOX     0, 0, 640, 2, 1
        BOX     0, 478, 640, 2, 1
        BOX     0, 0, 2, 480, 1
        BOX     638, 0, 2, 480, 1
        BOX     8, 4, 8, 6, 1
        BOX     24, 4, 8, 6, 1
        BOX     40, 4, 8, 6, 1
        BOX     56, 4, 8, 6, 1
        BOX     72, 4, 8, 6, 1
        BOX     0, 239, 640, 1, 1       # geometry markers as on screen 4
        BOX     319, 0, 1, 480, 1
        ret

scr_i13:
        call    restore
        mov     ax, 0x0013              # INT 10h AX=0013h: column 13, palette addresses 0-15 of Fig. 1-51
        int     0x10
        BOX     0, 0, 320, 2, 15
        BOX     0, 198, 320, 2, 15
        BOX     0, 0, 2, 200, 15
        BOX     318, 0, 2, 200, 15
        BOX     8, 4, 8, 6, 15
        BOX     24, 4, 8, 6, 15
        BOX     40, 4, 8, 6, 15
        BOX     56, 4, 8, 6, 15
        BOX     72, 4, 8, 6, 15
        BOX     88, 4, 8, 6, 15
        xor     si, si                  # 16 swatches, colour = palette address, 15x40 px at (32+16k, 40)
1:      mov     ax, si
        mov     cl, 4
        shl     ax, cl
        add     ax, 32
        mov     word ptr [rx], ax
        mov     word ptr [ry], 40
        mov     word ptr [rw], 15
        mov     word ptr [rh], 40
        mov     word ptr [rc], si
        push    si
        call    box
        pop     si
        inc     si
        cmp     si, 16
        jb      1b
        ret

# box: filled rectangle by INT 10h AH=0Ch (rx, ry, rw, rh, rc); the ROM keeps every register but AX
box:    mov     dx, word ptr [ry]
        mov     si, word ptr [rh]
1:      mov     cx, word ptr [rx]
        mov     di, word ptr [rw]
2:      mov     ax, word ptr [rc]
        mov     ah, 0x0C
        xor     bx, bx
        int     0x10
        inc     cx
        dec     di
        jnz     2b
        inc     dx
        dec     si
        jnz     1b
        ret

# ================= data =================
scrtab: .word   scr_text, scr_cga4, scr_cga6, scr_m11, scr_m13, scr_i11, scr_i13

# segment, height, interleaved, kind, bars, left frame byte, right frame byte, words to clear
p_cga4: .word   0xB800, 200, 1, 1, 1, 0xF0, 0x0F, 8192
p_cga6: .word   0xB800, 200, 1, 0, 2, 0xC0, 0x03, 8192
p_m11:  .word   0xA000, 480, 0, 0, 3, 0xC0, 0x03, 32768

# TR Figure 1-49: horizontal and vertical registers (index, value), index 12h = sync polarity
t_m11:  .byte   0x00,0x30, 0x01,0x27, 0x02,0x2A, 0x03,0x26, 0x04,0xFF, 0x05,0x0A, 0x06,0xDF, 0x07,0xE9, 0x09,0x00, 0x12,0x04, 0xFF
t_400:  .byte   0x00,0x30, 0x01,0x27, 0x02,0x2A, 0x03,0x26, 0x04,0xB0, 0x05,0x0D, 0x06,0x8F, 0x07,0x9B, 0x09,0x00, 0x12,0x46, 0xFF

# x, y, w, h, colour: frame 2 px (white = 255) and four ID bars
rtab13:
        .word   0, 0, 320, 2, 255
        .word   0, 198, 320, 2, 255
        .word   0, 0, 2, 200, 255
        .word   318, 0, 2, 200, 255
        .word   8, 4, 8, 6, 255
        .word   24, 4, 8, 6, 255
        .word   40, 4, 8, 6, 255
        .word   56, 4, 8, 6, 255

# TR Figure 1-51: power-on palette addresses 0-15 (R, G, B)
pal16:  .byte   0x00,0x00,0x00, 0x00,0x00,0x2A, 0x00,0x2A,0x00, 0x00,0x2A,0x2A
        .byte   0x2A,0x00,0x00, 0x2A,0x00,0x2A, 0x2A,0x15,0x00, 0x2A,0x2A,0x2A
        .byte   0x15,0x15,0x15, 0x15,0x15,0x3F, 0x15,0x3F,0x15, 0x15,0x3F,0x3F
        .byte   0x3F,0x15,0x15, 0x3F,0x15,0x3F, 0x3F,0x3F,0x15, 0x3F,0x3F,0x3F

s_t1:   .asciz  "MCGA TEST 1/7 - TEXT 80x25 (MODE 3)"
s_t2:   .asciz  "Any key: next screen. 1-5: jump (1 text, 2 CGA4, 3 CGA6, 4 MCGA 11h, 5 MCGA 13h, 6-7 the same by INT 10h)."
s_t3:   .asciz  "Graphics screens: number of white bars at top left = screen number - 1."
s_fg:   .asciz  "FOREGROUND COLOUR "
s_bg:   .asciz  "BACKGROUND COLOURS 0-F:"

# variables
cur:    .word   0
vSeg:   .word   0
vH:     .word   0
vCga:   .word   0
vKind:  .word   0
vBars:  .word   0
vFl:    .word   0
vFr:    .word   0
vClr:   .word   0
rx:     .word   0
ry:     .word   0
rw:     .word   0
rh:     .word   0
rc:     .word   0
