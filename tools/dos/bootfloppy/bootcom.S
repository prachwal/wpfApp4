# bootcom.S - Tiny 8086 DOS-less boot-sector .COM loader (512 bytes).
# Loads sectors_to_load sectors starting at LBA 1 (CHS 0/0/2) into 0x1000:0x0100,
# installs a minimal INT 21h handler (AH=02h, 09h, 4Ch) at 0000:0084, and jumps to the .COM.
        .intel_syntax noprefix
        .code16
        .arch i8086
        .text
        .globl _start

_start:
        cli
        xor     ax, ax
        mov     ds, ax
        mov     es, ax
        mov     ss, ax
        mov     sp, 0x7C00
        cld
        sti
        mov     byte ptr [boot_drive], dl

        # Load sectors_to_load sectors starting at LBA 1 (sector=2, head=0, cyl=0) -> 0x1000:0x0100
        mov     ax, 0x1000
        mov     es, ax
        mov     bx, 0x0100

        xor     ch, ch
        mov     cl, byte ptr [sectors_to_load]
        jcxz    install_int21
        mov     si, cx

read_loop:
        mov     di, 3
retry_read:
        mov     ah, 0x02
        mov     al, 0x01
        mov     ch, byte ptr [cur_cyl]
        mov     cl, byte ptr [cur_sec]
        mov     dh, byte ptr [cur_head]
        mov     dl, byte ptr [boot_drive]
        int     0x13
        jnc     read_ok
        xor     ah, ah
        mov     dl, byte ptr [boot_drive]
        int     0x13
        dec     di
        jnz     retry_read

        mov     ax, 0x0E45              # 'E'
        mov     bx, 0x0007
        int     0x10
halt_loop:
        cli
        hlt
        jmp     halt_loop

read_ok:
        add     bx, 512
        jnc     1f
        mov     ax, es
        add     ax, 0x1000
        mov     es, ax
1:
        inc     byte ptr [cur_sec]
        mov     al, byte ptr [cur_sec]
        cmp     al, byte ptr [sectors_per_track]
        jbe     2f
        mov     byte ptr [cur_sec], 1
        xor     byte ptr [cur_head], 1
        jnz     2f
        inc     byte ptr [cur_cyl]
2:
        dec     si
        jnz     read_loop

install_int21:
        cli
        xor     ax, ax
        mov     ds, ax
        mov     word ptr [0x0084], offset int21_handler
        mov     word ptr [0x0086], ax
        sti

run_com:
        cli
        mov     ax, 0x1000
        mov     ds, ax
        mov     es, ax
        mov     ss, ax
        mov     sp, 0xFFFE
        sti
        push    ax
        mov     ax, 0x0100
        push    ax
        xor     ax, ax
        retf

int21_handler:
        cmp     ah, 0x02
        je      dos_putchar
        cmp     ah, 0x09
        je      dos_puts
        cmp     ah, 0x4C
        je      dos_exit
        iret

dos_putchar:
        push    ax
        push    bx
        mov     al, dl
        mov     ah, 0x0E
        mov     bx, 0x0007
        int     0x10
        pop     bx
        pop     ax
        iret

dos_puts:
        push    ax
        push    bx
        push    si
        mov     si, dx
1:      lodsb
        cmp     al, '$'
        je      2f
        mov     ah, 0x0E
        mov     bx, 0x0007
        int     0x10
        jmp     1b
2:      pop     si
        pop     bx
        pop     ax
        iret

dos_exit:
        sti
        xor     ax, ax
        mov     ds, ax
        mov     si, offset s_restart
1:      lodsb
        or      al, al
        jz      2f
        mov     ah, 0x0E
        mov     bx, 0x0007
        int     0x10
        jmp     1b
2:      xor     ah, ah
        int     0x16
        jmp     run_com

boot_drive:     .byte 0
cur_cyl:        .byte 0
cur_head:       .byte 0
cur_sec:        .byte 2
s_restart:      .asciz "\r\n[Key=Restart]"

        .org    508
sectors_to_load:
        .byte   1
sectors_per_track:
        .byte   9
        .word   0xAA55
