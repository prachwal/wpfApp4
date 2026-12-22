; INT 15h/89h enters protected mode. Success writes a marker and halts.
        .286p
        .model small
        .stack 100h
        .data
gdt     db 8 dup (0)
gdtDesc dw 047h, 0
        db 0, 092h, 0, 0
idtDesc dw 07FFh, 0
        db 0, 092h, 0, 0
dsDesc  dw 0FFFFh, 0
        db 0, 092h, 0, 0
esDesc  dw 0FFFFh, 0
        db 0, 092h, 0, 0
ssDesc  dw 0FFFFh, 0
        db 0, 092h, 0, 0
csDesc  dw 0FFFFh, 0
        db 0, 09Ah, 0, 0
tempDesc db 8 dup (0)
vidDesc dw 0FFFFh, 8000h
        db 0Bh, 092h, 0, 0
idt     db 2048 dup (0)
msgFail db 'INT15/89 failed', 13, 10, '$'
        .code
start:
        mov     ax, @data
        mov     ds, ax
        ; Fill base fields from segment:offset addresses.
        mov     ax, ds
        lea     bx, gdt
        lea     di, gdtDesc
        call    set_base
        mov     ax, ds
        lea     bx, idt
        lea     di, idtDesc
        call    set_base
        mov     ax, ds
        xor     bx, bx
        lea     di, dsDesc
        call    set_base
        mov     ax, es
        xor     bx, bx
        lea     di, esDesc
        call    set_base
        mov     ax, ss
        xor     bx, bx
        lea     di, ssDesc
        call    set_base
        mov     ax, cs
        xor     bx, bx
        lea     di, csDesc
        call    set_base
        push    ds
        pop     es
        lea     si, gdt
        mov     bx, 2820h           ; IRQ 0..7 at 20h, IRQ 8..15 at 28h
        mov     ah, 89h
        int     15h
        jc      failed
        cli                         ; now running with protected selectors
        mov     ax, 40h
        mov     es, ax
        mov     word ptr es:[0], 02F50h
        mov     word ptr es:[2], 02F4Dh
        mov     word ptr es:[4], 02F38h
        mov     word ptr es:[6], 02F39h
        mov     word ptr es:[8], 02F20h
        mov     word ptr es:[10], 02F4Fh
        mov     word ptr es:[12], 02F4Bh
halted:
        hlt
        jmp     short halted
failed:
        mov     ax, @data
        mov     ds, ax
        lea     dx, msgFail
        mov     ah, 09h
        int     21h
        mov     ax, 4C01h
        int     21h
; AX = segment, BX = offset, DS:DI = descriptor.
set_base proc near
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        add     ax, bx
        adc     dx, 0
        mov     word ptr [di+2], ax
        mov     byte ptr [di+4], dl
        ret
set_base endp
        end start
