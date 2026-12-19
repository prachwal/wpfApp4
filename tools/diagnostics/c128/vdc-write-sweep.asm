; Sweep an unguarded R31 write after R19 makes the VDC busy.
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
        LDX #18
        JSR read
        STA oldhi
        LDX #19
        JSR read
        STA oldlo
        LDA #0
        STA sample
        STA offset
trial:  JSR address
        LDX #31
        LDA #$5A
        JSR write
        ; Enter the NOP sled at an offset determined by the trial.
        LDA #16
        SEC
        SBC sample
        STA $FB
        LDA #$20
        STA $FC
        LDX #18
        LDA #$30
        JSR write
        LDX #19
        LDA #0
wait19: BIT $D600
        BPL wait19
        STX $D600
        STA $D601
        JMP ($00FB)
attempt:
        LDX #31
        STX $D600
        LDA #$A5
        STA $D601
        LDA $D600
        STA status
wait:   BIT $D600
        BPL wait
        LDY offset
        LDA sample
        STA results,Y
        INY
        LDA status
        STA results,Y
        INY
        LDX #19
        JSR read
        STA results,Y
        INY
        JSR address
        LDX #31
        JSR read
        STA results,Y
        INY
        STY offset
        INC sample
        LDA sample
        CMP #17
        BNE trial
        LDX #18
        LDA oldhi
        JSR write
        LDX #19
        LDA oldlo
        JSR write
        PLA
        STA $FC
        PLA
        STA $FB
        PLA
        STA $D030
        PLP
        LDX #0
print:  LDA results,X
        PHA
        LSR A
        LSR A
        LSR A
        LSR A
        JSR hex
        PLA
        JSR hex
        INX
        TXA
        AND #3
        BNE next
        LDA #32
        JSR $FFD2
next:   CPX #68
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
address:
        LDX #18
        LDA #$30
        JSR write
        LDX #19
        LDA #0
        JMP write
write:  BIT $D600
        BPL write
        STX $D600
        STA $D601
        RTS
read:   BIT $D600
        BPL read
        STX $D600
        LDA $D601
        RTS
sample: DB 0
offset: DB 0
status: DB 0
oldhi: DB 0
oldlo: DB 0
signature: DB "VDCWS"
results: DS 68
        ORG $2000
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        JMP attempt
