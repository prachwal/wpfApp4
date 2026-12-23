; DOS COM test of an upper-memory allocation. Run with DOS=UMB and a UMB provider.
; INT 21h/58h controls the UMB link and allocation strategy; restore both on exit.
        org 0
        push cs
        pop ds
        mov ax, 5800h
        int 21h
        jc init_failed
        mov word ptr [strategy+100h], ax
        mov ax, 5802h
        int 21h
        jc init_failed
        mov byte ptr [linked+100h], al
        mov ax, 5803h
        mov bx, 1
        int 21h
        jc init_failed
        jmp linked_ok
init_failed:
        jmp unavailable
linked_ok:
        mov ax, 5801h
        mov bx, 40h             ; first fit, UMB only
        int 21h
        jc restore
        mov ah, 48h
        mov bx, 10h              ; 256 bytes
        int 21h
        jc restore
        mov es, ax
        cmp ax, 0A000h
        jb release
        mov word ptr es:[0], 1357h
        mov word ptr es:[0FEh], 2468h
        cmp word ptr es:[0], 1357h
        jne release
        cmp word ptr es:[0FEh], 2468h
        jne release
        mov byte ptr [passed+100h], 1
release:
        mov ah, 49h
        int 21h
        jnc restore
        mov byte ptr [passed+100h], 0
restore:
        mov ax, 5801h
        mov bx, word ptr [strategy+100h]
        int 21h
        mov ax, 5803h
        xor bx, bx
        mov bl, byte ptr [linked+100h]
        int 21h
        cmp byte ptr [passed+100h], 1
        jne unavailable
        mov dx, success+100h
        mov ah, 09h
        int 21h
        mov ax, 4C00h
        int 21h
unavailable:
        mov dx, failure+100h
        mov ah, 09h
        int 21h
        mov ax, 4C01h
        int 21h
strategy: dw 0
linked:   db 0
passed:   db 0
success:  db 'U','M','B','R','T',' ','P','A','S','S',':',' ','O','K',13,10,'$'
failure:  db 'U','M','B','R','T',' ','F','A','I','L',13,10,'$'
