; AT BIOS INT 15h extended-memory size and block move services.
        .286
        .model small
        .stack 100h
        .data
msgSize db 'INT15/88 KiB: $'
msgOk   db 'INT15/87 OK', 13, 10, '$'
msgFail db 'INT15 failed, status: $'
lineEnd db 13, 10, '$'
source  dw 1234h, 5678h
target  dw 0, 0
table   db 16 dup (0)
srcDesc dw 3, 0
        db 0, 93h, 0, 0
dstDesc dw 3, 0
        db 0, 93h, 0, 0
        db 16 dup (0)
        .code
start:
        mov     ax, @data
        mov     ds, ax
        mov     ah, 88h
        int     15h
        jc      failed
        push    ax
        lea     dx, msgSize
        call    print_string
        pop     ax
        call    print_hex
        lea     dx, lineEnd
        call    print_string
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     bx, ax
        add     ax, offset source
        adc     dx, 0
        mov     word ptr srcDesc+2, ax
        mov     byte ptr srcDesc+4, dl
        mov     ax, bx
        mov     dx, ds
        mov     cl, 12
        shr     dx, cl
        add     ax, offset target
        adc     dx, 0
        mov     word ptr dstDesc+2, ax
        mov     byte ptr dstDesc+4, dl
        push    ds
        pop     es
        lea     si, table
        mov     cx, 2
        mov     ah, 87h
        int     15h
        jc      failed
        mov     ax, target
        cmp     ax, word ptr source
        jne     mismatch
        mov     ax, target+2
        cmp     ax, word ptr source+2
        jne     mismatch
        lea     dx, msgOk
        call    print_string
        jmp     short done
mismatch:
        mov     ah, 0FFh
failed:
        push    ax
        lea     dx, msgFail
        call    print_string
        pop     ax
        mov     al, ah
        xor     ah, ah
        call    print_hex
        lea     dx, lineEnd
        call    print_string
done:
        mov     ax, 4C00h
        int     21h
        include at_print.inc
        end start
