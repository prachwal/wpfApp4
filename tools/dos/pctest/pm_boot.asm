; Raw boot harness for the PMODE acceptance programs. The builder patches cfg.
        org 0
        db 0EAh
        dw start, 07C0h         ; normalize CS to the boot sector
start:
        cli
        xor ax, ax
        mov ss, ax
        mov sp, 7C00h
        mov ax, 07C0h
        mov ds, ax
        mov byte ptr [drive], dl
        sti
        mov ax, 1000h           ; fixed MZ load segment
        mov es, ax
        xor bx, bx
        mov ax, 0200h
        mov al, byte ptr [sectors]
        mov cx, 2               ; cylinder 0, sector 2
        xor dh, dh
        mov dl, byte ptr [drive]
        int 13h
        jc read_failed
        cli
        mov ax, word ptr [initial_ss]
        mov ss, ax
        mov sp, word ptr [initial_sp]
        mov ax, word ptr [initial_cs]
        push ax
        mov ax, word ptr [initial_ip]
        push ax
        mov ax, 0FF0h           ; PSP segment; programs do not use DOS services
        mov ds, ax
        mov es, ax
        sti
        retf
read_failed:
        mov ax, 0E45h           ; display E on BIOS read failure
        int 10h
        cli
halt_failed:
        hlt
        jmp short halt_failed
        db 41h,54h,32h,38h,36h,43h,46h,47h ; AT286CFG
initial_cs: dw 0
initial_ip: dw 0
initial_ss: dw 0
initial_sp: dw 0
sectors: db 0
drive: db 0
