using System.Linq;
using Cheque.Core;
using Xunit;

public class PhotoResamplerTests
{
    private static PhotoPixels Plain(int w, int h, byte v)
    {
        var d = new byte[w * h * 4];
        for (var i = 0; i < d.Length; i += 4) { d[i] = v; d[i + 1] = v; d[i + 2] = v; d[i + 3] = 255; }
        return new PhotoPixels(w, h, d);
    }

    [Theory]
    [InlineData(2000, 256)]   // made much smaller
    [InlineData(100, 256)]    // zoomed in past the photo's own pixels
    public void A_plain_photo_stays_the_same_colour_at_any_size(int side, int outSize)
    {
        var photo = new PhotoPyramid(Plain(side, side, 120));
        var o = PhotoResampler.Render(photo, 0, 0, side, outSize);
        Assert.Equal(outSize, o.Width);
        Assert.All(Enumerable.Range(0, outSize * outSize), i => Assert.InRange((int)o.Data[i * 4], 119, 121));
    }

    [Fact]
    public void Turning_right_moves_the_top_left_corner_to_the_top_right()
    {
        var p = Plain(3, 2, 0);
        p.Data[0] = 200;                                   // top-left pixel
        var r = p.RotateRight();
        Assert.Equal(2, r.Width);
        Assert.Equal(3, r.Height);
        Assert.Equal(200, r.Data[(0 * 2 + 1) * 4]);        // now at the top right
    }

    [Fact]
    public void See_through_parts_become_white()
    {
        var p = new PhotoPixels(1, 1, new byte[] { 0, 0, 0, 0 }).OnWhite();
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, p.Data);
    }

    [Fact]
    public void A_view_past_the_edge_is_filled_with_the_background()
    {
        var photo = new PhotoPyramid(Plain(50, 50, 0));
        var o = PhotoResampler.Render(photo, -100, -100, 40, 40, 0xF4);
        Assert.Equal(0xF4, o.Data[0]);
    }
}
