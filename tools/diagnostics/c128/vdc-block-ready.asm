; Measure VDC R30 ready delay for fill and copy, at 1 MHz.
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
        LDA $FB
        PHA
        LDA $FC
        PHA
        LDX #0
        STX group
        LDA #24
        STA $D600
        LDA $D601
        STA oldmode
groupstart:
        LDA #0
        STA sample
trial:  BIT $D600
        BPL trial
        LDA oldmode
        AND #$7F
        LDX group
        CPX #16
        BCC fill
        ORA #$80
fill:   LDX #24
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
        LDX #31
        LDA #$55
        JSR write
wait31: BIT $D600
        BPL wait31
        LDA #$A0
        SEC
        SBC sample
        STA $FB
        LDA #$20
        STA $FC
        LDA #30
        STA $D600
        LDX group
        LDA counts,X
        STA $D601
        JMP ($00FB)
record: LDA $D600
        BMI found
        INC sample
        LDA sample
        CMP #161
        BNE trial
found:  LDX group
        LDA sample
        STA results,X
        INC group
        LDA group
        CMP #32
        BEQ done
        JMP groupstart
done:
        LDX #24
        LDA oldmode
        JSR write
        PLA
        STA $FC
        PLA
        STA $FB
        PLA
        STA $D030
        PLP
        LDA #0
        STA group
print:  LDX group
        LDA results,X
        PHA
        LSR A
        LSR A
        LSR A
        LSR A
        JSR hex
        PLA
        JSR hex
        LDA #32
        JSR $FFD2
        INC group
        LDA group
        CMP #32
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
oldmode: DB 0
group:  DB 0
sample: DB 0
counts: DB 1,4,7,8,9,15,16,17,23,24,25,31,32,64,128,0
        DB 1,4,7,8,9,15,16,17,23,24,25,31,32,64,128,0
results: DS 32
        ORG $2000
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        JMP record
