; FPU387.ASM - 80387 real-mode DOS acceptance program.
; Exercises FSIN, FCOS, FPREM1, and 387 FSAVE/FRSTOR state restoration.
        .387
        .model small
        .stack 128
        .data
okText  db '387 OK',13,10,'$'
badText db '387 FAIL',13,10,'$'
sinInput dq 3FE8000000000000h
sinValue dq 0
cosInput dq 3FE8000000000000h
cosValue dq 0
numerator dq 401C000000000000h
denominator dq 4000000000000000h
remainder dq 0
savedFpu  db 108 dup (0)
restored  dd 0
tenToNine dq 41CDCD6500000000h
realcode segment word public 'CODE' use16
        assume cs:realcode
start:
        mov     ax, @data
        mov     ds, ax
        finit

        fld     qword ptr sinInput
        fsin
        fstp    qword ptr sinValue
        fld     qword ptr sinValue
        fmul    tenToNine
        fistp   dword ptr restored
        cmp     dword ptr restored, 681638760
        jne     failed

        fld     qword ptr cosInput
        fcos
        fstp    qword ptr cosValue
        fld     qword ptr cosValue
        fmul    tenToNine
        fistp   dword ptr restored
        cmp     dword ptr restored, 731688869
        jne     failed

        fld     qword ptr denominator
        fld     qword ptr numerator
        fprem1
        fstp    qword ptr remainder
        fstp    st(0)
        fld     qword ptr remainder
        fistp   dword ptr restored
        cmp     dword ptr restored, -1
        jne     failed

        finit
        fld     qword ptr numerator
        fld     qword ptr denominator
        fnsave  byte ptr savedFpu
        finit
        fldz
        frstor  byte ptr savedFpu
        fistp   dword ptr restored
        cmp     dword ptr restored, 2
        jne     failed
        fistp   dword ptr restored
        cmp     dword ptr restored, 7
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
