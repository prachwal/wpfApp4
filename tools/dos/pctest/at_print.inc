; DOS INT 21h output helpers. DS must address the program data segment.
print_string proc near
        mov     ah, 09h
        int     21h
        ret
print_string endp

; Print AX as four hexadecimal digits, preserving AX, BX, CX and DX.
print_hex proc near
        push    ax
        push    bx
        push    cx
        push    dx
        mov     bx, ax
        mov     cx, 4
hex_digit:
        rol     bx, 1
        rol     bx, 1
        rol     bx, 1
        rol     bx, 1
        mov     dl, bl
        and     dl, 0Fh
        add     dl, '0'
        cmp     dl, '9'
        jbe     hex_output
        add     dl, 7
hex_output:
        mov     ah, 02h
        int     21h
        loop    hex_digit
        pop     dx
        pop     cx
        pop     bx
        pop     ax
        ret
print_hex endp
