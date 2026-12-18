; C128 native mode, 8502 at 1 MHz. Sweep the ready bit after writing R19.
; Each result is one extra NOP (2 CPU cycles), from 0 through 32 NOPs.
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
        STX sample
trial:  BIT $D600
        BPL trial
        LDA #$20
        SEC
        SBC sample
        STA $FB
        LDA #$1F
        STA $FC
        LDA #19
        STA $D600
        LDA #0
        STA $D601
        JMP ($00FB)
record: LDA $D600
        AND #$80
        LDX sample
        STA results,X
        INC sample
        LDA sample
        CMP #33
        BNE trial
        PLA
        STA $FC
        PLA
        STA $FB
        PLA
        STA $D030
        PLP
        LDX #0
print:  LDA results,X
        BEQ busy
        LDA #$31
        BNE emit
busy:   LDA #$30
emit:   PHA
        TXA
        PHA
        TSX
        LDA $0102,X
        JSR $FFD2
        PLA
        TAX
        PLA
        INX
        CPX #33
        BNE print
        LDA #13
        JSR $FFD2
        RTS
sample: DB 0
results: DS 33
        ORG $1F00
sled:   DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        DB $EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA,$EA
        JMP record
