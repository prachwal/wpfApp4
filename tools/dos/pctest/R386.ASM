; R386.ASM - 80386 real-mode DOS acceptance program.
; Builds with Open Watcom and prints 386 OK when 32-bit execution succeeds.
        .386
        .model small
        .stack 128
        .data
okText  db '386 OK',13,10,'$'
badText db '386 FAIL',13,10,'$'
scratch dd 0
realcode segment word public 'CODE' use16
        assume cs:realcode
start:
        mov     ax, @data
        mov     ds, ax
        mov     eax, 12345678h
        mov     ebx, eax
        shl     ebx, 1
        cmp     ebx, 2468ACF0h
        jne     failed
        mov     eax, offset scratch - 8
        mov     ecx, 1
        mov     ebx, 7Fh
        mov     dword ptr [eax+ecx*4+4], ebx
        mov     ebx, dword ptr [eax+ecx*4+4]
        cmp     ebx, 7Fh
        jne     failed
        sete    al
        movzx   ebx, al
        cmp     ebx, 1
        jne     failed
        mov     dx, offset okText
        jmp     print
failed:
        mov     dx, offset badText
print:
        mov     ah, 09h
        int     21h
        mov     ax, 4C00h
        int     21h
realcode ends
        end     start
