using System.Reflection;
using System.Timers;
using System.Windows.Threading;
using WpfApp4.Controls;
using WpfApp4.Emu.Devices.Fdc;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class DriveTileTests
{
    [Fact]
    public void DriveTile_DefaultProperties_MatchExpectedValues()
    {
        bool showWritable = false;
        bool isReadOnlyMode = true;
        bool canWrite = false;
        bool isWritable = true;
        bool hasMedia = true;
        bool allowDrop = false;
        DriveActivity activity = DriveActivity.Write;

        RunOnSta(() =>
        {
            DriveTile tile = new();
            showWritable = tile.ShowWritableCheckBox;
            isReadOnlyMode = tile.IsReadOnlyMode;
            canWrite = tile.CanWrite;
            isWritable = tile.IsWritable;
            hasMedia = tile.HasMedia;
            allowDrop = tile.AllowDrop;
            activity = tile.Activity;
        });

        Assert.True(showWritable);
        Assert.False(isReadOnlyMode);
        Assert.True(canWrite);
        Assert.False(isWritable);
        Assert.False(hasMedia);
        Assert.True(allowDrop);
        Assert.Equal(DriveActivity.Idle, activity);
    }

    [Fact]
    public void DriveTile_HasNoInternalTimers()
    {
        FieldInfo[] fields = typeof(DriveTile).GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.DoesNotContain(fields, f =>
            f.FieldType == typeof(DispatcherTimer)
            || f.FieldType == typeof(System.Timers.Timer)
            || f.FieldType == typeof(System.Threading.Timer));
    }

    [Fact]
    public void DriveTile_DependencyProperties_RoundTripValues()
    {
        bool showWritable = true;
        bool isReadOnlyMode = false;
        bool hasMedia = false;
        DriveActivity activity = DriveActivity.Idle;
        string? caption = null;
        string? mediaText = null;
        DriveFace face = DriveFace.Generic;
        bool isMoving = false;

        RunOnSta(() =>
        {
            DriveTile tile = new()
            {
                ShowWritableCheckBox = false,
                IsReadOnlyMode = true,
                HasMedia = true,
                Activity = DriveActivity.Read,
                Caption = "C:",
                MediaText = "dos.img",
                Face = DriveFace.Floppy,
                IsMoving = true,
            };

            showWritable = tile.ShowWritableCheckBox;
            isReadOnlyMode = tile.IsReadOnlyMode;
            hasMedia = tile.HasMedia;
            activity = tile.Activity;
            caption = tile.Caption;
            mediaText = tile.MediaText;
            face = tile.Face;
            isMoving = tile.IsMoving;
        });

        Assert.False(showWritable);
        Assert.True(isReadOnlyMode);
        Assert.True(hasMedia);
        Assert.Equal(DriveActivity.Read, activity);
        Assert.Equal("C:", caption);
        Assert.Equal("dos.img", mediaText);
        Assert.Equal(DriveFace.Floppy, face);
        Assert.True(isMoving);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
