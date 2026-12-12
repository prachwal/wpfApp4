using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;

namespace WpfApp4.Emu.Tests.Cpu.Mos6502;

public sealed class Cpu6502Tests
{
    [Fact]
    public void Reset_ShouldLoadPcFromResetVector()
    {
        var bus = new TestBus();
        bus.Write(0xFFFC, 0x34);
        bus.Write(0xFFFD, 0x12);
        var cpu = new Cpu6502(bus);

        cpu.ProgramCounter.Should().Be(0x1234);
        cpu.GetRegister("SP").Should().Be(0xFD);
        cpu.GetRegister("P").Should().Be(0x24);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x08)]
    public void NmosReset_ShouldNotChangeDecimalFlag(int decimalFlag)
    {
        var (cpu, _) = CreateCpu(0x0200, 0xEA);
        cpu.SetRegister("P", 0x20 | decimalFlag);

        cpu.Reset();

        (cpu.GetRegister("P") & 0x08).Should().Be(decimalFlag);
    }

    [Fact]
    public void SoPin_FallingEdgeSetsOverflowFlag()
    {
        var (cpu, _) = CreateCpu(0x0200, 0xEA);

        cpu.SetSoPin(false);
        cpu.SetSoPin(false);
        (cpu.GetRegister("P") & 0x40).Should().Be(0x40);

        cpu.SetRegister("P", 0x24);
        cpu.SetSoPin(false);
        (cpu.GetRegister("P") & 0x40).Should().Be(0, "a held-low SO pin does not create another falling edge");
        cpu.SetSoPin(true);
        cpu.SetSoPin(false);
        (cpu.GetRegister("P") & 0x40).Should().Be(0x40);
    }

    [Fact]
    public void ProgramCounter_ShouldWrap_WhenOpcodeFetchStartsAtFFFF()
    {
        var (cpu, _) = CreateCpu(0xFFFF, 0xEA);

        cpu.Step();

        cpu.ProgramCounter.Should().Be(0);
    }

    [Theory]
    [InlineData(0x00, true, false)]
    [InlineData(0x80, false, true)]
    [InlineData(0x01, false, false)]
    public void Lda_ShouldSetZeroAndNegativeFlags(byte value, bool zero, bool negative)
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xA9, value);

        cpu.Step();

        cpu.GetRegister("A").Should().Be(value);
        (cpu.GetRegister("P") & 0x02).Should().Be(zero ? 0x02 : 0);
        (cpu.GetRegister("P") & 0x80).Should().Be(negative ? 0x80 : 0);
    }

    [Fact]
    public void Adc_ShouldSetCarryAndOverflow_WhenSignedOverflow()
    {
        var (cpu, _) = CreateCpu(0x0200, 0x69, 0x50);
        cpu.SetRegister("A", 0x50);
        cpu.Step();

        cpu.GetRegister("A").Should().Be(0xA0);
        (cpu.GetRegister("P") & 0x41).Should().Be(0x40);
    }

    [Fact]
    public void Adc_Decimal_ShouldProduceBcd()
    {
        var (cpu, _) = CreateCpu(0x0200, 0x69, 0x28);
        cpu.SetRegister("A", 0x19);
        cpu.SetRegister("P", 0x28);
        cpu.Step();

        cpu.GetRegister("A").Should().Be(0x47);
    }

    [Theory]
    [InlineData(0x99, 0x01, 0x00, 0x81, 0xC3)]
    [InlineData(0xFF, 0x01, 0x66, 0x03, 0x03)]
    public void Adc_Decimal_ShouldMatchReferenceResultAndFlags(byte accumulator, byte operand, byte result, byte expectedFlags, byte flagMask)
    {
        var (cpu, _) = CreateCpu(0x0200, 0x69, operand);
        cpu.SetRegister("A", accumulator);
        cpu.SetRegister("P", 0x28);

        cpu.Step();

        cpu.GetRegister("A").Should().Be(result);
        (cpu.GetRegister("P") & flagMask).Should().Be(expectedFlags);
    }

    [Fact]
    public void Sbc_Decimal_InvalidBcd_ShouldMatchNmosReferenceExample()
    {
        var (cpu, _) = CreateCpu(0x0200, 0xE9, 0x0B);
        cpu.SetRegister("A", 0x00);
        cpu.SetRegister("P", 0x29);

        cpu.Step();

        cpu.GetRegister("A").Should().Be(0x9F);
    }

    [Fact]
    public void Sbc_Decimal_InvalidBcd_ShouldMatchBruceClarkReferenceForAllInvalidOperandPairs()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xE9, 0x00);
        for (var accumulator = 0; accumulator <= byte.MaxValue; accumulator++)
        for (var operand = 0; operand <= byte.MaxValue; operand++)
        {
            var accumulatorIsValidBcd = (accumulator & 0x0F) <= 9 && (accumulator & 0xF0) <= 0x90;
            var operandIsValidBcd = (operand & 0x0F) <= 9 && (operand & 0xF0) <= 0x90;
            if (accumulatorIsValidBcd && operandIsValidBcd)
                continue;

            bus.Write(0x0201, (byte)operand);
            foreach (var carryIn in new[] { 0, 1 })
            {
                cpu.SetRegister("PC", 0x0200);
                cpu.SetRegister("A", accumulator);
                cpu.SetRegister("P", 0x28 | carryIn);

                var lowDifference = (accumulator & 0x0F) - (operand & 0x0F) - (1 - carryIn);
                var lowBorrow = lowDifference < 0;
                var lowResult = lowBorrow ? ((lowDifference - 6) & 0x0F) : lowDifference & 0xFF;
                var adjustedOperandHigh = ((operand & 0xF0) + (lowBorrow ? 0x0F : 0)) & 0xFF;
                var intermediate = (accumulator & 0xF0) | lowResult;
                var highDifference = intermediate - adjustedOperandHigh - (lowBorrow ? 1 : 0);
                var expectedAccumulator = (byte)(highDifference < 0 ? highDifference - 0x60 : highDifference);
                // HWRM §3.2 / IJO10: NMOS SBC flags come from the uncorrected binary subtraction.
                var binaryDifference = accumulator - operand - (1 - carryIn);
                var binaryResult = binaryDifference & 0xFF;
                var expectedFlags = (binaryDifference >= 0 ? 0x01 : 0)
                    | ((binaryResult & 0x80) != 0 ? 0x80 : 0)
                    | (binaryResult == 0 ? 0x02 : 0)
                    | (((accumulator ^ operand) & (accumulator ^ binaryResult) & 0x80) != 0 ? 0x40 : 0);

                cpu.Step();

                cpu.GetRegister("A").Should().Be(expectedAccumulator,
                    $"SBC ${accumulator:X2} - ${operand:X2} with C={carryIn}");
                (cpu.GetRegister("P") & 0xC3).Should().Be(expectedFlags,
                    $"NMOS decimal result flags for SBC ${accumulator:X2} - ${operand:X2} with C={carryIn}");
            }
        }
    }

    [Fact]
    public void Adc_Decimal_InvalidBcd_ShouldMatchBruceClarkReferenceForAllInvalidOperandPairs()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0x69, 0x00);
        for (var accumulator = 0; accumulator <= byte.MaxValue; accumulator++)
        for (var operand = 0; operand <= byte.MaxValue; operand++)
        {
            var accumulatorIsValidBcd = (accumulator & 0x0F) <= 9 && (accumulator & 0xF0) <= 0x90;
            var operandIsValidBcd = (operand & 0x0F) <= 9 && (operand & 0xF0) <= 0x90;
            if (accumulatorIsValidBcd && operandIsValidBcd)
                continue;

            bus.Write(0x0201, (byte)operand);
            foreach (var carryIn in new[] { 0, 1 })
            {
                cpu.SetRegister("PC", 0x0200);
                cpu.SetRegister("A", accumulator);
                cpu.SetRegister("P", 0x28 | carryIn);

                var lowSum = (accumulator & 0x0F) + (operand & 0x0F) + carryIn;
                var lowCarry = lowSum >= 0x0A;
                var lowResult = lowCarry ? (lowSum + 6) & 0x0F : lowSum;
                var adjustedOperandHigh = ((operand & 0xF0) + (lowCarry ? 0x0F : 0)) & 0xFF;
                var intermediate = ((accumulator & 0xF0) | lowResult) + adjustedOperandHigh + (lowCarry ? 1 : 0);
                var preCorrectionResult = intermediate & 0xFF;
                var correctHigh = intermediate > 0xFF || preCorrectionResult >= 0xA0;
                var expectedAccumulator = (byte)(correctHigh ? preCorrectionResult + 0x60 : preCorrectionResult);
                // HWRM §3.2 / IJO10: NMOS ADC N/V use the intermediate after low-nibble correction,
                // while Z uses the binary sum and C uses the corrected decimal result.
                var expectedFlags = (correctHigh ? 0x01 : 0)
                    | ((preCorrectionResult & 0x80) != 0 ? 0x80 : 0)
                    | (((accumulator + operand + carryIn) & 0xFF) == 0 ? 0x02 : 0)
                    | ((~(accumulator ^ operand) & (accumulator ^ preCorrectionResult) & 0x80) != 0 ? 0x40 : 0);

                cpu.Step();

                cpu.GetRegister("A").Should().Be(expectedAccumulator,
                    $"ADC ${accumulator:X2} + ${operand:X2} with C={carryIn}");
                (cpu.GetRegister("P") & 0xC3).Should().Be(expectedFlags,
                    $"NMOS decimal result flags for ADC ${accumulator:X2} + ${operand:X2} with C={carryIn}");
            }
        }
    }

    [Theory]
    [InlineData(0x69, 0x00, 0x00, 0, 0x00, 0x02)]
    [InlineData(0x69, 0x79, 0x00, 1, 0x80, 0xC0)]
    [InlineData(0x69, 0x24, 0x56, 0, 0x80, 0xC0)]
    [InlineData(0x69, 0x93, 0x82, 0, 0x75, 0x41)]
    [InlineData(0x69, 0x89, 0x76, 0, 0x65, 0x01)]
    [InlineData(0x69, 0x89, 0x76, 1, 0x66, 0x03)]
    [InlineData(0x69, 0x80, 0xF0, 0, 0xD0, 0x41)]
    [InlineData(0x69, 0x80, 0xFA, 0, 0xE0, 0x81)]
    [InlineData(0x69, 0x2F, 0x4F, 0, 0x74, 0x00)]
    [InlineData(0x69, 0x6F, 0x00, 1, 0x76, 0x00)]
    [InlineData(0xE9, 0x00, 0x00, 0, 0x99, 0x80)]
    [InlineData(0xE9, 0x00, 0x00, 1, 0x00, 0x03)]
    [InlineData(0xE9, 0x00, 0x01, 1, 0x99, 0x80)]
    [InlineData(0xE9, 0x0A, 0x00, 1, 0x0A, 0x01)]
    [InlineData(0xE9, 0x0B, 0x00, 0, 0x0A, 0x01)]
    [InlineData(0xE9, 0x9A, 0x00, 1, 0x9A, 0x81)]
    [InlineData(0xE9, 0x9B, 0x00, 0, 0x9A, 0x81)]
    public void DecimalArithmetic_ShouldMatchVisual6502ReferenceFlags(
        byte opcode, byte accumulator, byte operand, int carryIn, byte expectedAccumulator, byte expectedFlags)
    {
        var (cpu, _) = CreateCpu(0x0200, opcode, operand);
        cpu.SetRegister("A", accumulator);
        cpu.SetRegister("P", 0x28 | carryIn);

        cpu.Step();

        cpu.GetRegister("A").Should().Be(expectedAccumulator);
        (cpu.GetRegister("P") & 0xC3).Should().Be(expectedFlags);
    }

    [Theory]
    [InlineData(0x10, 0x01, 1, 0x0F, 1)]
    [InlineData(0x00, 0x01, 1, 0xFF, 0)]
    [InlineData(0x10, 0x0F, 0, 0x00, 1)]
    public void Sbc_BinaryCarryFlag_ShouldIndicateNoBorrow(byte accumulator, byte operand, int carryIn, byte result, int carryOut)
    {
        var (cpu, _) = CreateCpu(0x0200, 0xE9, operand);
        cpu.SetRegister("A", accumulator);
        cpu.SetRegister("P", 0x20 | carryIn);

        cpu.Step();

        cpu.GetRegister("A").Should().Be(result);
        (cpu.GetRegister("P") & 0x01).Should().Be(carryOut);
    }

    [Theory]
    [InlineData(0xC9, 0x10, 0x0F, 0x01)]
    [InlineData(0xC9, 0x10, 0x10, 0x03)]
    [InlineData(0xC9, 0x10, 0x11, 0x80)]
    [InlineData(0xE0, 0x10, 0x0F, 0x01)]
    [InlineData(0xE0, 0x10, 0x10, 0x03)]
    [InlineData(0xE0, 0x10, 0x11, 0x80)]
    [InlineData(0xC0, 0x10, 0x0F, 0x01)]
    [InlineData(0xC0, 0x10, 0x10, 0x03)]
    [InlineData(0xC0, 0x10, 0x11, 0x80)]
    public void Compare_ShouldSetCarryWhenRegisterIsGreaterOrEqual(byte opcode, byte registerValue, byte operand, byte expectedFlags)
    {
        var (cpu, _) = CreateCpu(0x0200, opcode, operand);
        cpu.SetRegister(opcode switch { 0xE0 => "X", 0xC0 => "Y", _ => "A" }, registerValue);

        cpu.Step();

        (cpu.GetRegister("P") & 0x83).Should().Be(expectedFlags);
    }

    [Theory]
    [InlineData(0xC9, 0)]
    [InlineData(0xC9, 1)]
    [InlineData(0xE0, 0)]
    [InlineData(0xE0, 1)]
    [InlineData(0xC0, 0)]
    [InlineData(0xC0, 1)]
    public void Compare_ShouldPreserveOverflowFlag(byte opcode, int overflowFlag)
    {
        var (cpu, _) = CreateCpu(0x0200, opcode, 0x80);
        cpu.SetRegister(opcode switch { 0xE0 => "X", 0xC0 => "Y", _ => "A" }, 0x40);
        cpu.SetRegister("P", 0x20 | (overflowFlag == 0 ? 0 : 0x40));

        cpu.Step();

        (cpu.GetRegister("P") & 0x40).Should().Be(overflowFlag == 0 ? 0 : 0x40);
    }

    [Theory]
    [InlineData(0x0A, 0x81, 0, 0x02, 0x01)]
    [InlineData(0x0A, 0x00, 0, 0x00, 0x02)]
    [InlineData(0x4A, 0x01, 0, 0x00, 0x03)]
    [InlineData(0x4A, 0x80, 0, 0x40, 0x00)]
    [InlineData(0x2A, 0x80, 1, 0x01, 0x01)]
    [InlineData(0x2A, 0x00, 1, 0x01, 0x00)]
    [InlineData(0x6A, 0x01, 1, 0x80, 0x81)]
    [InlineData(0x6A, 0x00, 1, 0x80, 0x80)]
    public void AccumulatorShiftOrRotate_ShouldSetCarryAndResultFlags(byte opcode, byte accumulator, int carryIn, byte result, byte expectedFlags)
    {
        var (cpu, _) = CreateCpu(0x0200, opcode);
        cpu.SetRegister("A", accumulator);
        cpu.SetRegister("P", 0x20 | carryIn);

        cpu.Step();

        cpu.GetRegister("A").Should().Be(result);
        (cpu.GetRegister("P") & 0x83).Should().Be(expectedFlags);
    }

    [Theory]
    [InlineData(0xFE, 0x20, 0xFF, 0x20)]
    [InlineData(0xFF, 0x20, 0x00, 0x21)]
    public void AbsoluteXAddressCalculation_ShouldPreserveCarryAndDecimalFlags(byte lowAddress, byte highAddress, byte targetLow, byte targetHigh)
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xBD, lowAddress, highAddress);
        cpu.SetRegister("X", 1);
        cpu.SetRegister("P", 0x29);
        bus.Write((uint)((targetHigh << 8) | targetLow), 0x5A);

        cpu.Step();

        cpu.GetRegister("A").Should().Be(0x5A);
        (cpu.GetRegister("P") & 0x09).Should().Be(0x09);
    }

    [Theory]
    [InlineData("ZeroPageX")]
    [InlineData("ZeroPageY")]
    [InlineData("AbsoluteY")]
    [InlineData("IndexedIndirect")]
    [InlineData("IndirectIndexed")]
    public void OtherIndexedAddressCalculations_ShouldPreserveCarryAndDecimalFlags(string mode)
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xEA);
        var target = 0x2100;
        var resultRegister = "A";

        switch (mode)
        {
            case "ZeroPageX":
                bus.Write(0x0200, 0xB5);
                bus.Write(0x0201, 0xFF);
                cpu.SetRegister("X", 1);
                target = 0x0000;
                break;
            case "ZeroPageY":
                bus.Write(0x0200, 0xB6);
                bus.Write(0x0201, 0xFF);
                cpu.SetRegister("Y", 1);
                target = 0x0000;
                resultRegister = "X";
                break;
            case "AbsoluteY":
                bus.Write(0x0200, 0xB9);
                bus.Write(0x0201, 0xFF);
                bus.Write(0x0202, 0x20);
                cpu.SetRegister("Y", 1);
                break;
            case "IndexedIndirect":
                bus.Write(0x0200, 0xA1);
                bus.Write(0x0201, 0x10);
                bus.Write(0x0011, 0xFF);
                bus.Write(0x0012, 0x20);
                cpu.SetRegister("X", 1);
                target = 0x20FF;
                break;
            case "IndirectIndexed":
                bus.Write(0x0200, 0xB1);
                bus.Write(0x0201, 0x10);
                bus.Write(0x0010, 0xFF);
                bus.Write(0x0011, 0x20);
                cpu.SetRegister("Y", 1);
                break;
        }

        bus.Write((uint)target, 0x5A);
        cpu.SetRegister("P", 0x29);

        cpu.Step();

        cpu.GetRegister(resultRegister).Should().Be(0x5A);
        (cpu.GetRegister("P") & 0x09).Should().Be(0x09);
    }

    [Fact]
    public void AbsoluteXStore_ShouldUseIndexedAddressAndPreserveCarryAndDecimalFlags()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0x9D, 0xFF, 0x20);
        cpu.SetRegister("A", 0x5A);
        cpu.SetRegister("X", 1);
        cpu.SetRegister("P", 0x29);

        cpu.Step();

        bus.Read(0x2100).Should().Be(0x5A);
        (cpu.GetRegister("P") & 0x09).Should().Be(0x09);
    }

    [Theory]
    [InlineData("ZeroPageX")]
    [InlineData("ZeroPageY")]
    [InlineData("AbsoluteY")]
    [InlineData("IndexedIndirect")]
    [InlineData("IndirectIndexed")]
    public void OtherIndexedStores_ShouldUseIndexedAddressAndPreserveCarryAndDecimalFlags(string mode)
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xEA);
        var target = 0x2100;

        switch (mode)
        {
            case "ZeroPageX":
                bus.Write(0x0200, 0x95);
                bus.Write(0x0201, 0xFE);
                cpu.SetRegister("X", 2);
                cpu.SetRegister("A", 0x5A);
                target = 0x0000;
                break;
            case "ZeroPageY":
                bus.Write(0x0200, 0x96);
                bus.Write(0x0201, 0xFE);
                cpu.SetRegister("X", 0x5A);
                cpu.SetRegister("Y", 2);
                target = 0x0000;
                break;
            case "AbsoluteY":
                bus.Write(0x0200, 0x99);
                bus.Write(0x0201, 0xFF);
                bus.Write(0x0202, 0x20);
                cpu.SetRegister("A", 0x5A);
                cpu.SetRegister("Y", 1);
                break;
            case "IndexedIndirect":
                bus.Write(0x0200, 0x81);
                bus.Write(0x0201, 0x10);
                bus.Write(0x0011, 0xFF);
                bus.Write(0x0012, 0x20);
                cpu.SetRegister("A", 0x5A);
                cpu.SetRegister("X", 1);
                target = 0x20FF;
                break;
            case "IndirectIndexed":
                bus.Write(0x0200, 0x91);
                bus.Write(0x0201, 0x10);
                bus.Write(0x0010, 0xFF);
                bus.Write(0x0011, 0x20);
                cpu.SetRegister("A", 0x5A);
                cpu.SetRegister("Y", 1);
                break;
        }

        cpu.SetRegister("P", 0x29);

        cpu.Step();

        bus.Read((uint)target).Should().Be(0x5A);
        (cpu.GetRegister("P") & 0x09).Should().Be(0x09);
    }

    [Theory]
    [InlineData(0x7F, 0x80)]
    [InlineData(0xFF, 0x00)]
    public void AbsoluteXIncrement_ShouldUseIndexedAddressAndPreserveCarryAndDecimalFlags(byte initialValue, byte expectedValue)
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xFE, 0xFF, 0x20);
        cpu.SetRegister("X", 1);
        cpu.SetRegister("P", 0x29);
        bus.Write(0x2100, initialValue);

        cpu.Step();

        bus.Read(0x2100).Should().Be(expectedValue);
        (cpu.GetRegister("P") & 0x09).Should().Be(0x09);
    }

    [Fact]
    public void ZeroPageXIncrement_ShouldUseIndexedAddressAndPreserveCarryAndDecimalFlags()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xF6, 0xFE);
        cpu.SetRegister("X", 2);
        cpu.SetRegister("P", 0x29);
        bus.Write(0x0000, 0xFF);

        cpu.Step();

        bus.Read(0x0000).Should().Be(0x00);
        (cpu.GetRegister("P") & 0x09).Should().Be(0x09);
    }

    [Theory]
    [InlineData(0xD6, 0xFE, 0x00, 0x00, 0xFF)]
    [InlineData(0xDE, 0xFF, 0x20, 0x00, 0xFF)]
    public void DecrementIndexed_ShouldUseIndexedAddressAndPreserveCarryAndDecimalFlags(byte opcode, byte lowAddress, byte highAddress, byte targetLow, byte expectedValue)
    {
        var (cpu, bus) = CreateCpu(0x0200, opcode, lowAddress, highAddress);
        var target = opcode == 0xD6 ? 0x0000u : 0x2100u;
        cpu.SetRegister("X", opcode == 0xD6 ? 2 : 1);
        cpu.SetRegister("P", 0x29);
        bus.Write(target, targetLow);

        cpu.Step();

        bus.Read(target).Should().Be(expectedValue);
        (cpu.GetRegister("P") & 0x09).Should().Be(0x09);
    }

    [Fact]
    public void AdcAndSbc_Decimal_ShouldMatchAllValidBcdOperandsAndCarryInputs()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0x69, 0);

        for (var accumulator = 0; accumulator < 100; accumulator++)
        for (var operand = 0; operand < 100; operand++)
        for (var carry = 0; carry <= 1; carry++)
        {
            var accumulatorBcd = ToBcd(accumulator);
            var operandBcd = ToBcd(operand);

            bus.Write(0x0200, 0x69);
            bus.Write(0x0201, operandBcd);
            cpu.SetRegister("PC", 0x0200);
            cpu.SetRegister("A", accumulatorBcd);
            cpu.SetRegister("P", 0x28 | carry);
            cpu.Step();

            var sum = accumulator + operand + carry;
            cpu.GetRegister("A").Should().Be(ToBcd(sum % 100), $"ADC ${accumulatorBcd:X2} + ${operandBcd:X2} + C={carry}");
            var lowSum = (accumulatorBcd & 0x0F) + (operandBcd & 0x0F) + carry;
            if (lowSum >= 10) lowSum = ((lowSum + 6) & 0x0F) + 0x10;
            var intermediate = (accumulatorBcd & 0xF0) + (operandBcd & 0xF0) + lowSum;
            var correctedSum = intermediate >= 0xA0 ? intermediate + 0x60 : intermediate;
            var binarySum = (byte)(accumulatorBcd + operandBcd + carry);
            var expectedAdcFlags = (correctedSum > 0xFF ? 1 : 0)
                | (binarySum == 0 ? 0x02 : 0)
                | ((intermediate & 0x80) != 0 ? 0x80 : 0)
                | (((~(accumulatorBcd ^ operandBcd) & (accumulatorBcd ^ intermediate) & 0x80) != 0) ? 0x40 : 0);
            (cpu.GetRegister("P") & 0xC3).Should().Be(expectedAdcFlags,
                $"ADC flags for ${accumulatorBcd:X2} + ${operandBcd:X2} + C={carry}");

            bus.Write(0x0200, 0xE9);
            bus.Write(0x0201, operandBcd);
            cpu.SetRegister("PC", 0x0200);
            cpu.SetRegister("A", accumulatorBcd);
            cpu.SetRegister("P", 0x28 | carry);
            cpu.Step();

            var difference = accumulator - operand - (1 - carry);
            var decimalDifference = (difference % 100 + 100) % 100;
            cpu.GetRegister("A").Should().Be(ToBcd(decimalDifference), $"SBC ${accumulatorBcd:X2} - ${operandBcd:X2} - borrow={1 - carry}");
            var binaryResult = (byte)(accumulatorBcd - operandBcd - (1 - carry));
            var expectedFlags = (difference >= 0 ? 1 : 0)
                | (binaryResult == 0 ? 0x02 : 0)
                | ((binaryResult & 0x80) != 0 ? 0x80 : 0)
                | (((accumulatorBcd ^ operandBcd) & 0x80) != 0 && ((accumulatorBcd ^ binaryResult) & 0x80) != 0 ? 0x40 : 0);
            (cpu.GetRegister("P") & 0xC3).Should().Be(expectedFlags,
                $"SBC flags for ${accumulatorBcd:X2} - ${operandBcd:X2} - borrow={1 - carry}");
        }
    }

    [Fact]
    public void JmpIndirect_ShouldWrapWithinPage()
    {
        var (cpu, bus) = CreateCpu(0x0400, 0x6C, 0xFF, 0x02);
        bus.Write(0x02FF, 0x34);
        bus.Write(0x0200, 0x12);
        bus.Write(0x0300, 0x56);

        cpu.Step();

        cpu.ProgramCounter.Should().Be(0x1234);
    }

    [Fact]
    public void Brk_ShouldPushPcPlus2AndStatusWithBreakFlag()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0x00);
        bus.Write(0xFFFE, 0x78);
        bus.Write(0xFFFF, 0x56);

        cpu.Step();

        cpu.ProgramCounter.Should().Be(0x5678);
        bus.Read(0x01FD).Should().Be(0x02);
        bus.Read(0x01FC).Should().Be(0x02);
        (bus.Read(0x01FB) & 0x30).Should().Be(0x30);
        cpu.GetRegister("SP").Should().Be(0xFA);
    }

    [Fact]
    public void Brk_ShouldPreserveDecimalFlagOnNmos6502()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0x00);
        cpu.SetRegister("P", 0x28);

        cpu.Step();

        (cpu.GetRegister("P") & 0x08).Should().Be(0x08);
        (bus.Read(0x01FB) & 0x08).Should().Be(0x08);
    }

    [Fact]
    public void Irq_ShouldPreserveDecimalFlagOnNmos6502()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xEA);
        cpu.SetRegister("P", 0x28);
        cpu.SetIrq(true);

        cpu.Step();

        (cpu.GetRegister("P") & 0x08).Should().Be(0x08);
        (bus.Read(0x01FB) & 0x08).Should().Be(0x08);
    }

    [Fact]
    public void Nmi_ShouldPreserveDecimalFlagOnNmos6502()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xEA);
        cpu.SetRegister("P", 0x28);
        cpu.RaiseNmi();

        cpu.Step();

        (cpu.GetRegister("P") & 0x08).Should().Be(0x08);
        (bus.Read(0x01FB) & 0x08).Should().Be(0x08);
    }

    [Fact]
    public void Php_ShouldPushBreakAndUnusedBitsSetRegardlessOfInternalStatusValue()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0x08);
        cpu.SetRegister("P", 0xC1);

        cpu.Step();

        bus.Read(0x01FD).Should().Be(0xF1);
        cpu.GetRegister("SP").Should().Be(0xFC);
        cpu.GetRegister("P").Should().Be(0xC1, "PHP changes only the stack, not the live status register");
    }

    [Theory]
    [InlineData(0x24, 0x10, 0x00, 0x0010, 0xC0, 0x40, 0xC1)]
    [InlineData(0x24, 0x10, 0x00, 0x0010, 0x80, 0x00, 0x83)]
    [InlineData(0x2C, 0x00, 0x10, 0x1000, 0xC0, 0x40, 0xC1)]
    [InlineData(0x2C, 0x00, 0x10, 0x1000, 0x80, 0x00, 0x83)]
    public void Bit_ShouldSetNzFromAndAndNvFromMemory(byte opcode, byte low, byte high, ushort address, byte memoryValue, byte accumulator, byte expectedFlags)
    {
        var (cpu, bus) = CreateCpu(0x0200, opcode, low, high);
        bus.Write(address, memoryValue);
        cpu.SetRegister("A", accumulator);
        cpu.SetRegister("P", 0x01);

        cpu.Step();

        (cpu.GetRegister("P") & 0xC3).Should().Be(expectedFlags);
    }

    [Fact]
    public void Rti_ShouldRestoreStatusAndProgramCounter()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0x40);
        cpu.SetRegister("SP", 0xFA);
        bus.Write(0x01FB, 0xA5);
        bus.Write(0x01FC, 0x34);
        bus.Write(0x01FD, 0x12);

        cpu.Step();

        cpu.ProgramCounter.Should().Be(0x1234);
        cpu.GetRegister("P").Should().Be(0xA5);
        cpu.GetRegister("SP").Should().Be(0xFD);
    }

    [Theory]
    [InlineData(0x0200, 0x00, 2)]
    [InlineData(0x0200, 0x01, 3)]
    [InlineData(0x02FD, 0x01, 4)]
    public void Branch_ShouldAddCycle_WhenTakenAndPageCrossed(ushort pc, byte offset, int expectedCycles)
    {
        var (cpu, bus) = CreateCpu(pc, 0xD0, offset);
        cpu.SetRegister("P", expectedCycles == 2 ? 0x22 : 0x20);

        var result = cpu.Step();

        result.Cycles.Should().Be(expectedCycles);
    }

    [Fact]
    public void Irq_ShouldBeIgnored_WhenIFlagSet()
    {
        var (cpu, _) = CreateCpu(0x0200, 0xEA);
        cpu.SetIrq(true);

        cpu.Step();

        cpu.ProgramCounter.Should().Be(0x0201);
    }

    [Fact]
    public void Nmi_ShouldVectorThroughFFFA()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xEA);
        bus.Write(0xFFFA, 0x78);
        bus.Write(0xFFFB, 0x56);
        cpu.RaiseNmi();

        var result = cpu.Step();

        result.Cycles.Should().Be(7);
        cpu.ProgramCounter.Should().Be(0x5678);
    }

    [Fact]
    public void NmiLine_Rising_Edge_Latches_Nmi()
    {
        var (cpu, bus) = CreateCpu(0x0200, 0xEA, 0xEA, 0xEA, 0xEA);
        bus.Write(0xFFFA, 0x00);
        bus.Write(0xFFFB, 0x03);
        for (var i = 0; i < 16; i++)
            bus.Write((ushort)(0x0300 + i), 0xEA);

        // A line held asserted gives one NMI, not one per instruction.
        cpu.NmiLine = true;
        for (var i = 0; i < 4; i++)
            cpu.Step();
        cpu.ProgramCounter.Should().BeInRange(0x0300, 0x0305, "the NMI was served once and the handler runs");
        var pcAfterFirst = cpu.ProgramCounter;
        var spAfterFirst = cpu.GetRegister("SP");
        cpu.Step();
        cpu.Step();
        cpu.ProgramCounter.Should().Be((uint)(pcAfterFirst + 2));
        cpu.GetRegister("SP").Should().Be(spAfterFirst, "a held line does not retrigger");

        // Releasing and asserting again is a new edge.
        cpu.NmiLine = false;
        cpu.Step();
        cpu.NmiLine = true;
        cpu.Step();
        cpu.Step();
        cpu.GetRegister("SP").Should().Be((spAfterFirst - 3) & 0xFF, "the second edge pushed PC and P again");
    }

    // RDY (the 2A03 DMC and OAM DMA use it): reads wait while it is low, writes carry on, as on an NMOS 6502
    // (nesdev wiki "CPU pin out and signal description"). The core does this per cycle in Tick: a read cycle is
    // repeated (same address, no state change) until RDY is high again, a write cycle is executed. Step() on the
    // other hand loops until an instruction boundary, so it is only safe to call with RDY low on a boundary.
    [Fact]
    public void Rdy_Low_Halts_On_Read_But_Not_On_Write_Cycles()
    {
        // STA $10 = fetch, operand read, write.
        var (cpu, bus) = CreateCpu(0x0200, 0x85, 0x10);
        cpu.SetRegister("A", 0x77);
        cpu.Rdy = false;

        var cycles = new[] { cpu.Tick(), cpu.Tick(), cpu.Tick() };
        cpu.ProgramCounter.Should().Be(0x0200, "reads wait for RDY");
        cycles.Should().OnlyContain(c => c.Address == 0x0200 && !c.IsWrite);
        cpu.TotalCycles.Should().Be(3, "stalled cycles still count");

        cpu.Rdy = true;
        cpu.Tick(); // fetch
        cpu.Tick(); // operand
        cpu.Rdy = false;
        var write = cpu.Tick();

        write.Should().Be(new BusCycle(0x0010, 0x77, true));
        bus.Read(0x0010).Should().Be(0x77);
        cpu.InstructionBoundary.Should().BeTrue();
    }

    [Fact]
    public void Rdy_Stall_Disables_Unstable_Store_Mask()
    {
        // SHX $0500,Y: RDY holds the indexed dummy read immediately before the write.
        var (cpu, bus) = CreateCpu(0x0200, 0x9E, 0x00, 0x05);
        cpu.SetRegister("X", 0xA5);
        cpu.SetRegister("Y", 0x5A);
        cpu.Tick(); // opcode
        cpu.Tick(); // low operand
        cpu.Tick(); // high operand

        cpu.Rdy = false;
        cpu.Tick(); // stalled dummy read
        cpu.Rdy = true;
        cpu.Tick(); // dummy read
        cpu.Tick(); // write

        bus.Read(0x055A).Should().Be(0xA5);
    }

    private static (Cpu6502 Cpu, TestBus Bus) CreateCpu(ushort pc, params byte[] code)
    {
        var bus = new TestBus();
        for (var index = 0; index < code.Length; index++)
        {
            bus.Write((ushort)(pc + index), code[index]);
        }
        bus.Write(0xFFFC, (byte)pc);
        bus.Write(0xFFFD, (byte)(pc >> 8));
        var cpu = new Cpu6502(bus);
        return (cpu, bus);
    }

    private static byte ToBcd(int value) => (byte)(((value / 10) << 4) | (value % 10));

    private sealed class TestBus : IBus
    {
        private readonly byte[] _memory = new byte[0x10000];
        public byte Read(uint address) => _memory[address & 0xFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFF] = value;
    }
}
