; DOS COM program. Assemble with tools/asm/assemble.py 8086.
; The assembler emits padding for ORG 100h, so data addresses include the PSP offset.
; Read the boot sector through BIOS INT 13h from the first hard and floppy drives.
        org 0
        push cs
        pop ds
        push cs
        pop es
        mov dl, 80h
        call read_boot
        jc failed
        mov dx, hdd_ok+100h
        mov ah, 09h
        int 21h
        mov dl, 00h
        call read_boot
        jc failed
        mov dx, floppy_ok+100h
        mov ah, 09h
        int 21h
        mov ax, 4C00h
        int 21h
read_boot:
        push dx
        call read_sector
        jnc read_check
        ; A freshly inserted floppy may report a disk change on the first read.
        pop dx
        push dx
        xor ax, ax
        int 13h
        pop dx
        push dx
        call read_sector
read_check:
        pop dx
        jc bios_failed
        cmp word ptr [buffer+100h+510], 0AA55h
        jne signature_failed
        clc
        ret
read_sector:
        mov ax, 0201h
        mov cx, 1
        xor dh, dh
        mov bx, buffer+100h
        int 13h
        ret
bios_failed:
        mov byte ptr [status+100h], ah
        stc
        ret
signature_failed:
        mov byte ptr [status+100h], 0FFh
        stc
        ret
failed:
        mov dx, failure+100h
        mov ah, 09h
        int 21h
        mov al, byte ptr [status+100h]
        mov cl, 4
        shr al, cl
        call print_nibble
        mov al, byte ptr [status+100h]
        and al, 0Fh
        call print_nibble
        mov ax, 4C01h
        int 21h
print_nibble:
        add al, 30h
        cmp al, 39h
        jbe digit
        add al, 7
digit:
        mov dl, al
        mov ah, 02h
        int 21h
        ret
hdd_ok:    db 'I','N','T','1','3',' ','H','D','D',' ','O','K',13,10,'$'
floppy_ok: db 'I','N','T','1','3',' ','F','L','O','P','P','Y',' ','O','K',13,10,'$'
failure:   db 'I','N','T','1','3',' ','R','E','A','D',' ','F','A','I','L','E','D',13,10,'$'
status:    db 0
; DOS allocates the remaining COM segment; the buffer begins after the program.
buffer:    db 0
