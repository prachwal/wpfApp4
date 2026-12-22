; DOS COM: verify AT CMOS checksum and conventional memory against INT 12h.
; Assemble with tools/asm/assemble.py 8086. Leaves NMI enabled.
        org 0
        push cs
        pop ds
        xor dx, dx
        mov bl, 10h
        mov cx, 1Eh
sum_byte:
        mov al, bl
        out 70h, al
        in al, 71h
        xor ah, ah
        add dx, ax
        inc bl
        loop sum_byte
        mov al, 2Eh
        out 70h, al
        in al, 71h
        cmp al, dh
        jne failed
        mov al, 2Fh
        out 70h, al
        in al, 71h
        cmp al, dl
        jne failed
        mov al, 15h
        out 70h, al
        in al, 71h
        mov bl, al
        mov al, 16h
        out 70h, al
        in al, 71h
        mov bh, al
        int 12h
        cmp ax, bx
        jne failed
        mov dx, success+100h
        mov ah, 09h
        int 21h
        mov ax, 4C00h
        int 21h
failed:
        mov dx, failure+100h
        mov ah, 09h
        int 21h
        mov ax, 4C01h
        int 21h
success: db 'A','T','C','M','O','S',' ','O','K',13,10,'$'
failure: db 'A','T','C','M','O','S',' ','F','A','I','L',13,10,'$'
