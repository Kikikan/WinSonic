using WinSonic.ViewModels;

namespace WinSonic.Model.Tests;

/// <summary>Every seek reopens the stream: one user action must make one seek.</summary>
public class SeekGestureTests
{
    private static (SeekGesture, List<double>) Create()
    {
        var gesture = new SeekGesture();
        var seeks = new List<double>();
        gesture.Seek += seeks.Add;
        return (gesture, seeks);
    }

    [Fact]
    public void Clicking_the_seek_bar_seeks_once()
    {
        // The slider moves to the clicked spot before the press is seen; this used to seek twice and replay a moment.
        var (gesture, seeks) = Create();

        gesture.ValueChanged(30);
        gesture.PointerPressed();
        gesture.Flush(); // the key-press timer firing mid-click
        gesture.PointerReleased(30);
        gesture.PointerReleased(30); // losing pointer capture after release
        gesture.Flush();

        Assert.Equal([30.0], seeks);
    }

    [Fact]
    public void Dragging_seeks_once_where_it_was_let_go()
    {
        var (gesture, seeks) = Create();

        gesture.PointerPressed();
        foreach (var seconds in new[] { 10.0, 20, 30, 45 })
        {
            gesture.ValueChanged(seconds);
            gesture.Flush();
        }
        gesture.PointerReleased(45);

        Assert.Equal([45.0], seeks);
    }

    [Fact]
    public void Holding_an_arrow_key_seeks_once_it_is_released()
    {
        var (gesture, seeks) = Create();

        gesture.ValueChanged(35);
        gesture.ValueChanged(40);
        gesture.ValueChanged(45);
        gesture.Flush();

        Assert.Equal([45.0], seeks);
    }
}
