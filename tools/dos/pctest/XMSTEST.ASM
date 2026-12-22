; Exercise one XMS allocation, two moves and a free through the XMS entry point.
        .286
        .model small
        .stack 100h
        .data
msgOk   db 'XMS OK', 13, 10, '$'
msgFail db 'XMS FAILED', 13, 10, '$'
msgNone db 'XMS not installed', 13, 10, '$'
entry   dd 0
handle  dw 0
source  dw 1234h, 5678h
result  dw 0, 0
moveLen dd 4
srcHandle dw 0
srcOffset dd 0
dstHandle dw 0
dstOffset dd 0
        .code
start:
        mov     ax, @data
        mov     ds, ax
        mov     ax, 4300h
        int     2Fh
        cmp     al, 80h
        jne     absent
        mov     ax, 4310h
        int     2Fh
        mov     word ptr entry, bx
        mov     word ptr entry+2, es
        mov     ah, 09h             ; allocate 1 KiB
        mov     dx, 1
        call    dword ptr entry
        cmp     ax, 1
        jne     failed
        mov     handle, dx
        mov     word ptr dstHandle, dx
        mov     word ptr srcOffset, offset source
        mov     word ptr srcOffset+2, ds
        lea     si, moveLen
        mov     ah, 0Bh             ; conventional memory to XMS
        call    dword ptr entry
        cmp     ax, 1
        jne     free_failed
        mov     ax, handle
        mov     srcHandle, ax
        mov     word ptr srcOffset, 0
        mov     word ptr srcOffset+2, 0
        mov     dstHandle, 0
        mov     word ptr dstOffset, offset result
        mov     word ptr dstOffset+2, ds
        lea     si, moveLen
        mov     ah, 0Bh             ; XMS to conventional memory
        call    dword ptr entry
        cmp     ax, 1
        jne     free_failed
        mov     ax, result
        cmp     ax, word ptr source
        jne     free_failed
        mov     ax, result+2
        cmp     ax, word ptr source+2
        jne     free_failed
        call    free_handle
        cmp     ax, 1
        jne     failed
        lea     dx, msgOk
        jmp     short finish
free_failed:
        call    free_handle
failed:
        lea     dx, msgFail
        jmp     short finish
absent:
        lea     dx, msgNone
finish:
        call    print_string
        mov     ax, 4C00h
        int     21h
free_handle proc near
        mov     ah, 0Ah
        mov     dx, handle
        call    dword ptr entry
        ret
free_handle endp
        include at_print.inc
        end start
