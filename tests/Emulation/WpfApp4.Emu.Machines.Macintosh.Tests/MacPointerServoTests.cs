namespace WpfApp4.Emu.Machines.Macintosh.Tests;

public sealed class MacPointerServoTests
{
    /// <summary>The System's side: per frame the counts are applied, doubled when above the threshold (as System 4-6 do), and the cursor stays on the screen.</summary>
    private static (int X, int Y) System(int x, int y, int dx, int dy, int threshold)
    {
        static int Scale(int d, int t) => Math.Abs(d) > t ? d * 2 : d;
        return (Math.Clamp(x + Scale(dx, threshold), 0, 511), Math.Clamp(y + Scale(dy, threshold), 0, 341));
    }

    [Theory]
    [InlineData(17, 17, 428, 115, 4)]
    [InlineData(511, 341, 0, 0, 4)]
    [InlineData(200, 100, 203, 98, 4)]
    [InlineData(0, 0, 511, 341, 3)]
    [InlineData(100, 100, 100, 100, 4)]
    public void Servo_reaches_the_target_exactly_whatever_the_system_scaling(int sx, int sy, int tx, int ty, int threshold)
    {
        MacPointerServo servo = new();
        servo.MoveTo(tx, ty);
        (int x, int y) = (sx, sy);
        int frames = 0;
        while (servo.Active && frames++ < MacPointerServo.TimeoutFrames)
        {
            if (servo.Step(x, y, false, out int dx, out int dy)) (x, y) = System(x, y, dx, dy, threshold);
        }
        Assert.True(servo.Reached);
        Assert.False(servo.TimedOut);
        Assert.Equal((tx, ty), (x, y));
        Assert.True(frames < 200, $"took {frames} frames");
    }

    [Fact]
    public void Servo_is_done_only_after_the_position_stayed_on_the_target_for_three_frames()
    {
        MacPointerServo servo = new();
        servo.MoveTo(50, 50);
        Assert.False(servo.Step(50, 50, false, out _, out _));
        Assert.False(servo.Step(50, 50, false, out _, out _));
        Assert.True(servo.Step(49, 50, false, out int dx, out _)); // a late edge moved it: not done, the servo corrects
        Assert.Equal(1, dx);
        Assert.True(servo.Active);
        Assert.False(servo.Step(50, 50, false, out _, out _)); // cooling down after the correction
        for (int i = 0; i < 4; i++) servo.Step(50, 50, false, out _, out _);
        Assert.True(servo.Reached);
        Assert.False(servo.Active);
    }

    [Fact]
    public void Servo_waits_while_the_mouse_still_has_counts_and_clamps_the_target_to_the_screen()
    {
        MacPointerServo servo = new();
        servo.MoveTo(9999, -5);
        Assert.Equal((511, 0), (servo.TargetX, servo.TargetY));
        Assert.False(servo.Step(0, 0, pending: true, out _, out _));
        Assert.True(servo.Step(0, 0, pending: false, out int dx, out int dy));
        Assert.Equal((16, 0), (dx, dy));
        Assert.False(servo.Step(0, 0, false, out _, out _)); // settling
    }

    [Fact]
    public void Servo_gives_up_when_the_pointer_never_moves_and_can_be_cancelled()
    {
        MacPointerServo servo = new();
        servo.MoveTo(300, 200);
        for (int i = 0; i < MacPointerServo.TimeoutFrames + 5; i++) servo.Step(10, 10, false, out _, out _); // a system that is not tracking
        Assert.True(servo.TimedOut);
        Assert.False(servo.Active);
        servo.MoveTo(5, 5); servo.Cancel();
        Assert.False(servo.Step(10, 10, false, out _, out _));
    }

    [Fact]
    public void Follow_changes_only_the_target_while_running_so_the_wait_after_a_push_is_kept()
    {
        MacPointerServo servo = new();
        servo.Follow(100, 100);
        Assert.True(servo.Step(0, 0, false, out _, out _)); // first push
        servo.Follow(120, 100); // the host pointer moved on
        Assert.False(servo.Step(16, 0, false, out _, out _)); // still the wait of one frame after the push
        Assert.True(servo.Step(16, 0, false, out int dx, out _));
        Assert.Equal(16, dx);
        servo.Follow(120, 100); // the same target again does not restart anything
        Assert.True(servo.Active);
    }

    [Fact]
    public void Follow_keeps_up_with_a_moving_host_pointer_and_settles_on_it_when_it_stops()
    {
        MacPointerServo servo = new();
        (int x, int y) = (10, 10);
        for (int frame = 0; frame < 120; frame++)
        {
            servo.Follow(10 + frame * 4, 10 + frame * 2); // 240 px/s across and 120 px/s down
            if (servo.Step(x, y, false, out int dx, out int dy)) (x, y) = System(x, y, dx, dy, 4);
            if (frame > 60) Assert.True(Math.Abs(x - servo.TargetX) < 30 && Math.Abs(y - servo.TargetY) < 30, $"frame {frame}: pointer {x},{y} target {servo.TargetX},{servo.TargetY}");
        }
        int frames = 0;
        while (servo.Active && frames++ < 100)
            if (servo.Step(x, y, false, out int dx, out int dy)) (x, y) = System(x, y, dx, dy, 4);
        Assert.True(servo.Reached);
        Assert.Equal((servo.TargetX, servo.TargetY), (x, y));
    }
}
