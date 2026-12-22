; DOS COM diagnostic for AT interrupt-controller interfaces.
; Assemble with tools/asm/assemble.py 8086, as for atdisk.asm.
; Alters PIT channel 2 while testing; run on a disposable DOS session.
        org 0
        push cs
        pop ds
        pushf
        cli
        in al, 21h
        mov byte ptr [master_mask+100h], al
        in al, 0A1h
        mov byte ptr [slave_mask+100h], al
        mov al, 0A5h
        out 21h, al
        out 0A1h, al
        in al, 21h
        cmp al, 0A5h
        jne pic_failed
        in al, 0A1h
        cmp al, 0A5h
        jne pic_failed
        mov byte ptr [result+100h], 0
        jmp pic_restore
pic_failed:
        mov byte ptr [result+100h], 1
pic_restore:
        mov al, byte ptr [master_mask+100h]
        out 21h, al
        mov al, byte ptr [slave_mask+100h]
        out 0A1h, al
        popf
        cmp byte ptr [result+100h], 0
        je pic_pass
        jmp failed
pic_pass:
        mov dx, pic_ok+100h
        call print

        ; Channel 1 refresh toggles system-control port B bit 4.
        in al, 61h
        and al, 10h
        mov bl, al
        mov cx, 0FFFFh
refresh_wait:
        in al, 61h
        and al, 10h
        cmp al, bl
        jne refresh_ok
        loop refresh_wait
        jmp failed
refresh_ok:
        mov dx, refresh_msg+100h
        call print

        ; Channel 2 terminal count drives port 61h bit 5, speaker disabled.
        in al, 61h
        mov byte ptr [port_b+100h], al
        and al, 0Ch
        out 61h, al
        mov al, 0B0h
        out 43h, al
        mov al, 40h
        out 42h, al
        xor al, al
        out 42h, al
        in al, 61h
        and al, 0Fh
        or al, 1
        out 61h, al
        mov cx, 0FFFFh
pit_wait:
        in al, 61h
        test al, 20h
        jnz pit_ok
        loop pit_wait
        mov byte ptr [result+100h], 1
pit_ok:
        mov al, byte ptr [port_b+100h]
        and al, 0Fh
        out 61h, al
        cmp byte ptr [result+100h], 0
        je pit_pass
        jmp failed
pit_pass:
        mov dx, pit_msg+100h
        call print

        ; Read RTC register B and the keyboard controller command byte.
        mov al, 0Bh
        out 70h, al
        in al, 71h
        mov bl, al
        xor al, 1
        out 71h, al
        in al, 71h
        xor al, bl
        cmp al, 1
        mov al, bl
        out 71h, al
        je rtc_pass
        jmp failed
rtc_pass:
        mov dx, rtc_msg+100h
        call print
        mov cx, 0FFFFh
kbc_ready:
        in al, 64h
        test al, 2
        jz kbc_send
        loop kbc_ready
        jmp failed
kbc_send:
        mov al, 20h
        out 64h, al
        mov cx, 0FFFFh
kbc_wait:
        in al, 64h
        test al, 1
        jnz kbc_read
        loop kbc_wait
        jmp failed
kbc_read:
        in al, 60h
        mov dx, kbc_msg+100h
        call print
        mov ax, 4C00h
        int 21h
failed:
        mov dx, fail_msg+100h
        call print
        mov ax, 4C01h
        int 21h
print:
        mov ah, 09h
        int 21h
        ret
master_mask: db 0
slave_mask:  db 0
port_b:      db 0
result:      db 0
pic_ok:      db 'P','I','C',' ','O','K',13,10,'$'
refresh_msg: db 'R','E','F','R','E','S','H',' ','O','K',13,10,'$'
pit_msg:     db 'P','I','T',' ','O','K',13,10,'$'
rtc_msg:     db 'R','T','C',' ','O','K',13,10,'$'
kbc_msg:     db 'K','B','C',' ','O','K',13,10,'$'
fail_msg:    db 'A','T','I','R','Q',' ','F','A','I','L',13,10,'$'
