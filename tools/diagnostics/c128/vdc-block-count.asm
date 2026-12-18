; Read the address registers after each VDC block operation.
        ORG $1C01
        DW $1C0B, 10
        DB $9E, "7424", 0
        DW 0
        ORG $1D00
start:  PHP
        SEI
        LDA $D030
        PHA
        AND #$FE
        STA $D030
        LDX #24
        STX $D600
        LDA $D601
        STA oldmode
        LDA #0
        STA group
        STA offset
trial:  LDX group
        CPX #8
        LDA oldmode
        AND #$7F
        BCC mode
        ORA #$80
mode:   LDX #24
        JSR write
        LDX #31
        LDA #$55
        JSR write
        LDX #18
        LDA #$30
        JSR write
        LDX #19
        LDA #0
        JSR write
        LDX #32
        LDA #$28
        JSR write
        LDX #33
        LDA #0
        JSR write
        LDX group
        LDA counts,X
        LDX #30
        JSR write
wait:   BIT $D600
        BPL wait
        LDX #18
        JSR read
        LDX offset
        STA results,X
        INC offset
        LDX #19
        JSR read
        LDX offset
        STA results,X
        INC offset
        LDX #32
        JSR read
        LDX offset
        STA results,X
        INC offset
        LDX #33
        JSR read
        LDX offset
        STA results,X
        INC offset
        INC group
        LDA group
        CMP #16
        BEQ done
        JMP trial
done:
        LDX #24
        LDA oldmode
        JSR write
        PLA
        STA $D030
        PLP
        LDA #0
        STA offset
print:  LDX offset
        LDA results,X
        PHA
        LSR A
        LSR A
        LSR A
        LSR A
        JSR hex
        PLA
        JSR hex
        INC offset
        LDA offset
        AND #3
        BNE next
        LDA #32
        JSR $FFD2
next:   LDA offset
        CMP #64
        BNE print
        LDA #13
        JSR $FFD2
        RTS
hex:    AND #15
        CMP #10
        BCC digit
        CLC
        ADC #7
digit:  CLC
        ADC #48
        JMP $FFD2
write:  BIT $D600
        BPL write
        STX $D600
        STA $D601
        RTS
read:   STX $D600
        LDA $D601
        RTS
oldmode: DB 0
group:  DB 0
offset: DB 0
counts: DB 0,1,7,8,9,15,16,255,0,1,7,8,9,15,16,255
results: DS 64
