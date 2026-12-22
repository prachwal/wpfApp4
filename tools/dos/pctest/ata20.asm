; DOS COM: test balanced local A20 enable/disable through the XMS driver.
; Assemble with tools/asm/assemble.py 8086. Requires an installed XMS driver.
        org 0
        push cs
        pop ds
        mov ax, 4300h
        int 2Fh
        cmp al, 80h
        jne failed
        mov ax, 4310h
        int 2Fh
        mov [entry+100h], bx
        mov [entry+102h], es
        mov ah, 07h
        call far [entry+100h]
        mov [initial+100h], ax
        mov ah, 05h
        call far [entry+100h]
        cmp ax, 1
        jne failed
        mov ah, 07h
        call far [entry+100h]
        mov [enabled+100h], ax
        mov ah, 06h
        call far [entry+100h]
        cmp ax, 1
        jne failed
        mov ah, 07h
        call far [entry+100h]
        cmp ax, [initial+100h]
        jne failed
        mov ax, [enabled+100h]
        cmp ax, 1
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
entry:  dw 0, 0
initial: dw 0
enabled: dw 0
success: db 'A','2','0',' ','O','K',13,10,'$'
failure: db 'A','2','0',' ','F','A','I','L',13,10,'$'
