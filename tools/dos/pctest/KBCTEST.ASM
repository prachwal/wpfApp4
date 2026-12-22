; Observe 8042 status and BIOS keyboard availability without consuming input.
        .286
        .model small
        .stack 100h
        .data
statusMsg db '8042 status: $'
keyMsg    db 13, 10, 'BIOS keyboard pending: $'
yesMsg    db 'yes', 13, 10, '$'
noMsg     db 'no', 13, 10, '$'
        .code
start:
        mov     ax, @data
        mov     ds, ax
        lea     dx, statusMsg
        call    print_string
        in      al, 64h
        xor     ah, ah
        call    print_hex
        lea     dx, keyMsg
        call    print_string
        mov     ah, 01h
        int     16h
        jz      no_key
        lea     dx, yesMsg
        jmp     short key_print
no_key:
        lea     dx, noMsg
key_print:
        call    print_string
        mov     ax, 4C00h
        int     21h
        include at_print.inc
        end start
