; 80386 paging acceptance program. Success displays PAGING OK at B800:0000.
        .386p
        .model small
        .stack 256

        .data
gdt     label byte
        db 8 dup (0)
codeDesc label byte
        dw 0FFFFh, 0
        db 0, 09Ah
        dw 00C0h
dataDesc label byte
        dw 0FFFFh, 0
        db 0, 092h
        dw 00C0h
flatDesc label byte
        dw 0FFFFh, 0
        db 0, 092h
        dw 0CFh
gdtEnd  label byte
gdtr    dw gdtEnd-gdt-1, 0
        dd 0
idt     db 14*8 dup (0)
pfGate  db 8 dup (0)
idtEnd  label byte
idtr    dw idtEnd-idt-1, 0
        dd 0
pagingStorage db 16383 dup (0)
pageDirPhys dd 0
pageDirOff dd 0
pageTab0Phys dd 0
pageTab0Off dd 0
pageTab1Phys dd 0
pageTab1Off dd 0
pfSeen   dd 0
pfLinear dd 0
pfError  dd 0
stackArea db 256 dup (0)
stackTop label byte
successText db 'PAGING OK'
failText db 'PAGING FAIL'

realcode segment word public 'CODE' use16
        assume cs:realcode
start:
        mov     ax, @data
        mov     ds, ax
        cli

; Build identity mapping for the first 4 MiB and a remapped 4 MiB window.
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     word ptr dataDesc+2, ax
        mov     byte ptr dataDesc+4, dl
        mov     ax, seg pmcode
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     word ptr codeDesc+2, ax
        mov     byte ptr codeDesc+4, dl
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        add     ax, offset gdt
        adc     dx, 0
        mov     word ptr gdtr+2, ax
        mov     word ptr gdtr+4, dx
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        add     ax, offset idt
        adc     dx, 0
        mov     word ptr idtr+2, ax
        mov     word ptr idtr+4, dx
        mov     word ptr pfGate, offset pf_handler
        mov     word ptr pfGate+2, 8
        mov     byte ptr pfGate+5, 08Eh
        mov     word ptr pfGate+6, 0
        lgdt    fword ptr gdtr
        lidt    fword ptr idtr

        mov     eax, ds
        shl     eax, 4
        mov     ebx, eax
        add     eax, offset pagingStorage
        add     eax, 0FFFh
        and     eax, 0FFFFF000h
        mov     dword ptr pageDirPhys, eax
        mov     edx, eax
        sub     edx, ebx
        mov     dword ptr pageDirOff, edx
        add     eax, 1000h
        mov     dword ptr pageTab0Phys, eax
        sub     eax, ebx
        mov     dword ptr pageTab0Off, eax
        add     eax, 1000h
        mov     dword ptr pageTab1Off, eax
        mov     edx, ebx
        add     edx, eax
        mov     dword ptr pageTab1Phys, edx

        mov     ax, ds
        mov     es, ax
        mov     edi, dword ptr pageDirOff
        xor     eax, eax
        mov     ecx, 3072
        rep     stosd
        mov     edi, dword ptr pageDirOff
        mov     eax, dword ptr pageTab0Phys
        or      eax, 3
        stosd
        mov     edi, dword ptr pageDirOff
        add     edi, 4
        mov     eax, dword ptr pageTab1Phys
        or      eax, 3
        stosd
        mov     edi, dword ptr pageTab0Off
        xor     eax, eax
        mov     ecx, 1024
fill_identity:
        mov     edx, eax
        or      edx, 3
        mov     dword ptr es:[edi], edx
        add     eax, 1000h
        add     edi, 4
        dec     ecx
        jnz     fill_identity
        mov     edi, dword ptr pageTab1Off
        mov     dword ptr es:[edi], 00200003h

        mov     eax, cr0
        or      eax, 1
        mov     cr0, eax
        db      66h, 0EAh
        dd      offset pm_entry
        dw      8
realcode ends

pmcode segment word public 'CODE' use32
        assume cs:pmcode
pm_entry:
        mov     ax, 10h
        mov     ds, ax
        mov     es, ax
        mov     ss, ax
        mov     esp, offset stackTop
        mov     ax, 18h
        mov     fs, ax
        mov     eax, dword ptr pageDirPhys
        mov     cr3, eax
        mov     eax, cr0
        or      eax, 80000000h
        mov     cr0, eax
        mov     eax, 00400000h
        mov     dword ptr fs:[eax], 12345678h
        cmp     dword ptr fs:[eax], 12345678h
        jne     fail
        mov     eax, 00800000h
faulting_read:
        mov     eax, dword ptr fs:[eax]
after_fault:
        cmp     dword ptr pfSeen, 1
        jne     fail
        cmp     dword ptr pfLinear, 00800000h
        jne     fail
        cmp     dword ptr pfError, 0
        jne     fail
        mov     esi, dword ptr pageDirOff
        test    dword ptr ds:[esi], 20h
        jz      fail
        add     esi, 4
        test    dword ptr ds:[esi], 20h
        jz      fail
        mov     esi, dword ptr pageTab1Off
        test    dword ptr ds:[esi], 20h
        jz      fail
        test    dword ptr ds:[esi], 40h
        jz      fail
        mov     esi, offset successText
        mov     edi, 0B8000h
        mov     ecx, 9
show_ok:
        mov     al, byte ptr ds:[esi]
        mov     ah, 07h
        mov     word ptr fs:[edi], ax
        inc     esi
        add     edi, 2
        dec     ecx
        jnz     show_ok
        hlt
        jmp     $-1
fail:
        mov     esi, offset failText
        mov     edi, 0B8000h
        mov     ecx, 11
show_fail:
        mov     al, byte ptr ds:[esi]
        mov     ah, 04h
        mov     word ptr fs:[edi], ax
        inc     esi
        add     edi, 2
        dec     ecx
        jnz     show_fail
        hlt
        jmp     $-1

pf_handler:
        mov     eax, cr2
        mov     dword ptr pfLinear, eax
        mov     eax, dword ptr ss:[esp]
        mov     dword ptr pfError, eax
        mov     dword ptr pfSeen, 1
        mov     dword ptr ss:[esp+4], offset after_fault
        add     esp, 4
        iretd
pmcode ends
        end start
