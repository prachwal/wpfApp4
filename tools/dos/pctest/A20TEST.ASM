; Check A20 aliasing and query an installed XMS manager without changing it.
        .286
        .model small
        .stack 100h
        .data
msgA20  db 'A20: $'
msgOn   db 'ON', 13, 10, '$'
msgOff  db 'OFF', 13, 10, '$'
msgXms  db 'XMS: $'
msgNone db 'not installed', 13, 10, '$'
msgFree db ' largest free KiB: $'
msgEnd  db 13, 10, '$'
xms_call dd 0
        .code
start:
        mov     ax, @data
        mov     ds, ax
        ; Compare 0000:0500 and FFFF:0510 (100500h), restoring both bytes.
        pushf
        cli
        push    ds
        push    es
        xor     ax, ax
        mov     ds, ax
        dec     ax
        mov     es, ax
        mov     bl, ds:[0500h]
        mov     bh, es:[0510h]
        mov     byte ptr ds:[0500h], 0
        mov     byte ptr es:[0510h], 0FFh
        mov     cl, ds:[0500h]
        mov     es:[0510h], bh
        mov     ds:[0500h], bl
        pop     es
        pop     ds
        popf
        push    cx
        lea     dx, msgA20
        call    print_string
        pop     cx
        test    cl, cl
        jnz     a20_off
        lea     dx, msgOn
        jmp     short a20_print
a20_off:
        lea     dx, msgOff
a20_print:
        call    print_string
        mov     ax, 4300h
        int     2Fh
        cmp     al, 80h
        jne     no_xms
        mov     ax, 4310h
        int     2Fh
        mov     word ptr xms_call, bx
        mov     word ptr xms_call+2, es
        lea     dx, msgXms
        call    print_string
        mov     ah, 08h
        call    dword ptr xms_call
        push    ax
        lea     dx, msgFree
        call    print_string
        pop     ax
        call    print_hex
        lea     dx, msgEnd
        call    print_string
        jmp     short done
no_xms:
        lea     dx, msgXms
        call    print_string
        lea     dx, msgNone
        call    print_string
done:
        mov     ax, 4C00h
        int     21h

        include at_print.inc
        end start
