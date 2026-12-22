; Read CMOS registers without reading register C (which acknowledges RTC IRQs).
        .286
        .model small
        .stack 100h
        .data
heading db 'CMOS index=value (0C skipped)', 13, 10, '$'
equals  db '=$'
lineEnd db 13, 10, '$'
        .code
start:
        mov     ax, @data
        mov     ds, ax
        lea     dx, heading
        call    print_string
        xor     bx, bx
next_reg:
        cmp     bl, 0Ch
        je      skip_reg
        mov     ax, bx
        call    print_hex
        lea     dx, equals
        call    print_string
        mov     al, bl
        out     70h, al
        in      al, 71h
        xor     ah, ah
        call    print_hex
        lea     dx, lineEnd
        call    print_string
skip_reg:
        inc     bl
        cmp     bl, 40h
        jb      next_reg
        mov     al, 0Dh         ; leave NMI enabled
        out     70h, al
        mov     ax, 4C00h
        int     21h
        include at_print.inc
        end start
