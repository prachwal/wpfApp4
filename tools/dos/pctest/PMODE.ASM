; PMODE.ASM - 80286 protected-mode acceptance program for IBM PC/AT.
; Open Watcom WASM syntax; builds as a small DOS EXE.
; Enables A20 through the AT 8042, loads a flat code descriptor and 1 MiB data
; descriptor, verifies a word above 1 MiB, then deliberately crosses the data
; segment limit. The #GP handler writes "PM OK" to color text memory.

        .286p
        .model small
        .stack 256

        .data
gdt     label byte
        db 8 dup (0)              ; null descriptor
codeDesc label byte
        dw 0FFFFh                 ; code limit
        dw 0                      ; code base low (filled from CS)
        db 0, 09Ah                ; code base high, access
        dw 0                      ; reserved
dataDesc label byte
        dw 1                      ; last valid byte: word at offset 0 is valid
        dw 0
        db 10h, 092h              ; data base 00100000h, writable, present
        dw 0                      ; reserved
videoDesc label byte
        dw 0FFFFh
        dw 8000h
        db 0Bh, 092h              ; color text memory at 000B8000h
        dw 0                      ; reserved
gdtEnd  label byte

gdtr    dw gdtEnd - gdt - 1
        dw 0
        db 0, 0

idt     db 13*8 dup (0)
gpGate  dw 0                      ; #GP handler offset
        dw 8                       ; code selector
        db 0, 086h                 ; 286 interrupt gate, present, DPL 0
        dw 0
idtEnd  label byte
idtr    dw idtEnd - idt - 1
        dw 0
        db 0, 0

        .code
start:
        mov     ax, @data
        mov     ds, ax
        mov     es, ax
        cli

; Fill the 24-bit physical base of the code descriptor from the current CS.
        mov     ax, cs
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     word ptr codeDesc+2, ax
        mov     byte ptr codeDesc+4, dl

; Build the physical GDT base from DS:offset.
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        add     ax, offset gdt
        adc     dx, 0
        mov     word ptr gdtr+2, ax
        mov     byte ptr gdtr+4, dl

; Build the physical IDT base from DS:offset and install the #GP gate.
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        add     ax, offset idt
        adc     dx, 0
        mov     word ptr idtr+2, ax
        mov     byte ptr idtr+4, dl
        mov     word ptr gpGate, offset gp_fault

        lgdt    fword ptr gdtr
        lidt    fword ptr idtr

; Set A20 using the 8042 output port (command D1, output-port value DF).
waitIn1:
        in      al, 64h
        test    al, 2
        jnz     waitIn1
        mov     al, 0D1h
        out     64h, al
waitIn2:
        in      al, 64h
        test    al, 2
        jnz     waitIn2
        mov     al, 0DFh
        out     60h, al

; LMSW enables PE. A far jump loads the protected code descriptor cache.
        smsw    ax
        or      ax, 1
        lmsw    ax
        db      0EAh                    ; far ptr16:16, now interpreted in protected mode
        dw      offset pm_entry
        dw      8

pm_entry:
        mov     ax, 10h
        mov     ds, ax
        mov     ax, 18h
        mov     es, ax
        mov     word ptr ds:[0], 04D50h ; "PM" at physical 00100000h
        cmp     word ptr ds:[0], 04D50h
        jne     pm_fail
        mov     al, byte ptr ds:[2]     ; expected #GP: limit is 1

pm_fail:
        mov     word ptr es:[0], 02F46h ; "F"
        mov     word ptr es:[2], 02F41h ; "A"
        mov     word ptr es:[4], 02F49h ; "I"
        mov     word ptr es:[6], 02F4Ch ; "L"
        hlt
        jmp     short pm_fail

gp_fault:
        mov     word ptr es:[0], 02F50h ; "P"
        mov     word ptr es:[2], 02F4Dh ; "M"
        mov     word ptr es:[4], 02F20h ; space
        mov     word ptr es:[6], 02F4Fh ; "O"
        mov     word ptr es:[8], 02F4Bh ; "K"
        hlt
        jmp     short gp_fault

        end     start
