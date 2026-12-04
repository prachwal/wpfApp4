# mcgabios - option ROM of the IBM PS/2 Model 25/30 MCGA for the emulator (C0000h, 8086 only). GNU as, written from scratch.
#
# Hooks INT 10h in front of the BIOS of the machine (GLaBIOS or any XT BIOS) and handles what that BIOS cannot:
#   AH=00h AL=11h (640x480x2) and AL=13h (320x200x256), bit 7 of AL = do not clear the memory
#   AH=0Fh (current mode) and AH=0Ch/0Dh (write/read a pixel) while mode 11h or 13h is set
# AH=00h with AL=0-6 is passed on to the BIOS, with the MCGA registers put back to the text/CGA state before it and the palette
# 0-15 reloaded after it; everything else goes straight on to the previous INT 10h.
#
# Modes are set with the registers of IBM PS/2 Model 25 Technical Reference (Jun 1987), "Video Subsystem" (TR 1-xx), exactly the
# values of McgaAdapter.ModeTables (Figures 1-49 and 1-50, TR pages 1-62 and 1-63):
#   mode 11h: 3D4h/3D5h 04=FF 05=0A 06=DF 07=E9 09=00 10=1A 11=30 12=04, 3D8h=18h, 3D9h=3Fh, 3DDh=00
#   mode 13h: 3D4h/3D5h 04=B0 05=0D 06=8F 07=9B 09=00 10=19 11=30 12=46, 3D8h=08h, 3D9h=30h, 3DDh=04
#   modes 0-3 and 4-6 (put back before the BIOS runs): 3DDh=00, index 10h=18h, 04=B0 05=0D 06=8F 07=9B 12=46
#   DAC (3C8h address, 3C9h R,G,B x 6 bits, auto-increment; TR 1-56 ... 1-61): addresses 0-15 = Figure 1-51. The rest is left alone:
#   the TR has no 256-colour default.
# The previous INT 10h vector is kept at 0040:00F0 (inter-application communication area) as a far JMP, because a ROM cannot hold it.
# Not done: AH=01h-0Bh and 0Eh in the graphics modes (cursor, scroll, characters), pages, XOR pixels, the font load. Pixels only.
#
# Build: wsl -e sh tools/mcgabios/build.sh [output_dir]   (default: roms/ibm-mcga, which git ignores; never commit the binary)

        .intel_syntax noprefix
        .code16
        .arch i8086
        .text
        .globl _start

        .macro SAVEALL
        push    es
        push    ds
        push    bp
        push    di
        push    si
        push    dx
        push    cx
        push    bx
        push    ax
        mov     bp, sp                  # [bp+0] AX, +2 BX, +4 CX, +6 DX, +8 SI, +10 DI, +12 BP, +14 DS, +16 ES
        cld
        .endm
        .macro RESTORE
        pop     ax
        pop     bx
        pop     cx
        pop     dx
        pop     si
        pop     di
        pop     bp
        pop     ds
        pop     es
        .endm

_start:
        .byte   0x55, 0xAA, 4           # signature, length in blocks of 512 B (4 = 2 KB; the last byte makes the sum 0)
# ---- init (the BIOS calls C000:0003) ----
        pushf                           # the BIOS scans during POST with interrupts off: keep the caller's flag (no STI here)
        push    ax
        push    dx
        push    ds
        push    es
        xor     ax, ax
        mov     ds, ax
        mov     ax, word ptr [0x42]     # previous INT 10h already ours (a repeated init)? then leave it
        mov     dx, cs
        cmp     ax, dx
        je      1f
        mov     ax, 0x40
        mov     es, ax
        mov     byte ptr es:[0xF0], 0xEA        # far JMP to the previous INT 10h
        mov     ax, word ptr [0x40]
        mov     word ptr es:[0xF1], ax
        mov     ax, word ptr [0x42]
        mov     word ptr es:[0xF3], ax
        cli
        mov     word ptr [0x40], offset int10
        mov     word ptr [0x42], cs
        and     byte ptr [0x410], 0xCF  # equipment word 0040:0010 bits 5-4 = 10b (80x25 colour). SW1 says EGA-like (00b), and GLaBIOS stops with
        or      byte ptr [0x410], 0x20  # a beep code (33h, after its ROM scan at E26A) when the bits are still 00b: a video ROM must set them
        mov     ax, 3                   # and, like every video option ROM, leave a text mode: GLaBIOS skips its own mode set when SW1 says EGA-like
        int     0x10
1:      pop     es
        pop     ds
        pop     dx
        pop     ax
        popf
        retf

# ================= INT 10h =================
int10:
        cmp     ah, 0x00
        jne     1f
        jmp     h00
1:      cmp     ah, 0x0F
        jne     2f
        jmp     h0f
2:      cmp     ah, 0x0C
        je      hpix
        cmp     ah, 0x0D
        je      hpix
chain:  .byte   0xEA, 0xF0, 0x00, 0x40, 0x00    # jmp far 0040:00F0
chain_frame:
        RESTORE
        jmp     chain

done:   RESTORE
        iret

# ---- AH=0Fh: AL = mode, AH = columns, BH = page (mode 11h and 13h only) ----
h0f:    SAVEALL
        mov     ax, 0x40
        mov     ds, ax
        mov     al, byte ptr [0x49]
        cmp     al, 0x11
        je      1f
        cmp     al, 0x13
        jne     chain_frame
1:      mov     byte ptr [bp + 0], al
        mov     al, byte ptr [0x4A]
        mov     byte ptr [bp + 1], al
        mov     al, byte ptr [0x62]
        mov     byte ptr [bp + 3], al
        jmp     done

# ---- AH=0Ch write / 0Dh read pixel: CX = x, DX = y, AL = colour (bit 0 only in mode 11h) ----
hpix:   SAVEALL
        mov     ax, 0x40
        mov     ds, ax
        mov     al, byte ptr [0x49]
        cmp     al, 0x13
        je      p13
        cmp     al, 0x11
        je      p11
        jmp     chain_frame
p13:    mov     cx, word ptr [bp + 4]
        mov     ax, word ptr [bp + 6]
        cmp     cx, 320
        jae     pdone
        cmp     ax, 200
        jae     pdone
        mov     bx, 320                 # offset = y * 320 + x (TR Figure 1-29: one byte per PEL)
        mul     bx
        add     ax, cx
        mov     bx, ax
        mov     ax, 0xA000
        mov     es, ax
        cmp     byte ptr [bp + 1], 0x0C
        jne     1f
        mov     al, byte ptr [bp + 0]
        mov     byte ptr es:[bx], al
        jmp     pdone
1:      mov     al, byte ptr es:[bx]
        mov     byte ptr [bp + 0], al
pdone:  jmp     done
p11:    mov     cx, word ptr [bp + 4]
        mov     ax, word ptr [bp + 6]
        cmp     cx, 640
        jae     pdone
        cmp     ax, 480
        jae     pdone
        mov     bx, 80                  # offset = y * 80 + x / 8, the most significant bit is the left PEL (TR 1-39)
        mul     bx
        mov     bx, ax
        mov     ax, cx
        mov     cl, 3
        shr     ax, cl
        add     bx, ax
        mov     cx, word ptr [bp + 4]
        and     cl, 7
        mov     ah, 0x80
        shr     ah, cl
        mov     dx, 0xA000
        mov     es, dx
        mov     al, byte ptr es:[bx]
        cmp     byte ptr [bp + 1], 0x0D
        je      p11r
        test    byte ptr [bp + 0], 1
        jz      p11c
        or      al, ah
        jmp     p11w
p11c:   not     ah
        and     al, ah
p11w:   mov     byte ptr es:[bx], al
        jmp     pdone
p11r:   and     al, ah
        jz      1f
        mov     al, 1
1:      mov     byte ptr [bp + 0], al
        jmp     pdone

# ---- AH=00h ----
h00:    SAVEALL
        mov     al, byte ptr [bp + 0]
        and     al, 0x7F
        cmp     al, 0x13
        jne     1f
        jmp     m13
1:      cmp     al, 0x11
        jne     2f
        jmp     m11
2:      cmp     al, 6
        jbe     3f
        jmp     chain_frame             # mode 7 and above: the BIOS decides
3:      mov     si, offset t_text       # BIOS mode: registers back to the text/CGA state, then the BIOS
        call    load_crtc
        mov     dx, 0x3DD
        xor     al, al
        out     dx, al
        RESTORE
        pushf
        .byte   0x9A, 0xF0, 0x00, 0x40, 0x00    # call far 0040:00F0 (the BIOS sets the mode)
        call    after_bios
        iret

m13:    mov     si, offset t_m13
        mov     di, offset r_m13
        mov     bl, 0x04                # 3DDh
        mov     bh, 0x08                # 3D8h
        mov     ch, 0x30                # 3D9h
        jmp     msetup
m11:    mov     si, offset t_m11
        mov     di, offset r_m11
        xor     bl, bl
        mov     bh, 0x18
        mov     ch, 0x3F
msetup: call    load_crtc               # SI = table (index 10h is in it)
        mov     dx, 0x3DD
        mov     al, bl
        out     dx, al
        mov     dx, 0x3D8
        mov     al, bh
        out     dx, al
        inc     dx
        mov     al, ch
        out     dx, al
        call    load_dac16
        mov     ax, 0x40                # BDA: mode, columns, regen length, rows - 1, 3D8h, 3D9h (record at DI, in this ROM)
        mov     ds, ax
        mov     ax, cs
        mov     es, ax
        mov     al, byte ptr es:[di]
        mov     byte ptr [0x49], al
        mov     ax, word ptr es:[di + 1]
        mov     word ptr [0x4A], ax
        mov     ax, word ptr es:[di + 3]
        mov     word ptr [0x4C], ax
        mov     al, byte ptr es:[di + 5]
        mov     byte ptr [0x84], al
        mov     al, byte ptr es:[di + 6]
        mov     byte ptr [0x65], al
        mov     al, byte ptr es:[di + 7]
        mov     byte ptr [0x66], al
        xor     ax, ax
        mov     word ptr [0x4E], ax
        mov     byte ptr [0x62], al
        mov     word ptr [0x63], 0x3D4
        mov     word ptr [0x85], 8
        mov     di, 0x50                # cursor positions of the 8 pages
        mov     cx, 8
        push    ds
        pop     es
        rep stosw
        test    byte ptr [bp + 0], 0x80 # bit 7: leave the memory as it is
        jnz     1f
        mov     ax, 0xA000              # TR Figure 1-52: the 64 KiB memory, shared with the text window
        mov     es, ax
        xor     di, di
        mov     cx, 0x8000
        xor     ax, ax
        rep stosw
1:      jmp     done

# after the BIOS has set mode 0-6: palette 0-15 again (mode 13h overwrote them); mode 6 gets 3D8h = 18h of TR Figure 1-49, column 6
# (a CGA BIOS writes 1Eh, whose bit 2 is B&W on the MCGA: the foreground would be palette address 07h, grey, TR 1-54).
after_bios:
        push    ax
        push    dx
        push    ds
        call    load_dac16
        mov     ax, 0x40
        mov     ds, ax
        cmp     byte ptr [0x49], 6
        jne     1f
        mov     dx, 0x3D8
        mov     al, 0x18
        out     dx, al
        mov     byte ptr [0x65], al
1:      pop     ds
        pop     dx
        pop     ax
        ret

# load_crtc: SI -> (index, value) pairs in this ROM for 3D4h/3D5h, ended by index FFh
load_crtc:
1:      lods    byte ptr cs:[si]
        cmp     al, 0xFF
        je      2f
        mov     ah, al
        lods    byte ptr cs:[si]
        xchg    ah, al                  # AL = index, AH = value
        mov     dx, 0x3D4
        out     dx, al
        inc     dx
        mov     al, ah
        out     dx, al
        jmp     1b
2:      ret

# load_dac16: palette addresses 0-15 (TR Figure 1-51); keeps every register
load_dac16:
        push    ax
        push    cx
        push    dx
        push    si
        push    ds
        push    cs
        pop     ds
        mov     dx, 0x3C8
        xor     al, al
        out     dx, al
        inc     dx
        mov     si, offset pal16
        mov     cx, 48
1:      lodsb
        out     dx, al
        loop    1b
        pop     ds
        pop     si
        pop     dx
        pop     cx
        pop     ax
        ret

# ================= data =================
# TR Figures 1-49/1-50 (index, value): mode 11 and mode 13 columns; the text/CGA state put back before the BIOS
t_m11:  .byte   0x10,0x1A, 0x00,0x30, 0x01,0x27, 0x02,0x2A, 0x03,0x26, 0x04,0xFF, 0x05,0x0A, 0x06,0xDF, 0x07,0xE9, 0x09,0x00, 0x11,0x30, 0x12,0x04, 0xFF
t_m13:  .byte   0x10,0x19, 0x00,0x30, 0x01,0x27, 0x02,0x2A, 0x03,0x26, 0x04,0xB0, 0x05,0x0D, 0x06,0x8F, 0x07,0x9B, 0x09,0x00, 0x11,0x30, 0x12,0x46, 0xFF
t_text: .byte   0x10,0x18, 0x04,0xB0, 0x05,0x0D, 0x06,0x8F, 0x07,0x9B, 0x12,0x46, 0xFF

# BDA values: mode, columns (word), regen length (word), rows - 1, 3D8h, 3D9h
r_m11:  .byte   0x11
        .word   80, 38400
        .byte   59, 0x18, 0x3F
r_m13:  .byte   0x13
        .word   40, 64000
        .byte   24, 0x08, 0x30

# TR Figure 1-51: palette addresses 0-15 (R, G, B)
pal16:  .byte   0x00,0x00,0x00, 0x00,0x00,0x2A, 0x00,0x2A,0x00, 0x00,0x2A,0x2A
        .byte   0x2A,0x00,0x00, 0x2A,0x00,0x2A, 0x2A,0x15,0x00, 0x2A,0x2A,0x2A
        .byte   0x15,0x15,0x15, 0x15,0x15,0x3F, 0x15,0x3F,0x15, 0x15,0x3F,0x3F
        .byte   0x3F,0x15,0x15, 0x3F,0x15,0x3F, 0x3F,0x3F,0x15, 0x3F,0x3F,0x3F

        .ascii  "MCGA option ROM for WpfApp4 (PS/2 Model 25/30), GNU as"
        .org    2047
        .byte   0                       # checksum, set by build.sh
