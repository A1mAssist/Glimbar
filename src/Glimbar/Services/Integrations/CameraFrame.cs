namespace Glimbar.Services.Integrations;

public sealed record CameraFrame
{
	public byte[] Pixels { get; set; }

	public int Width { get; set; }

	public int Height { get; set; }

	public int Stride { get; set; }

	public long Version { get; set; }

	public CameraFrame(byte[] pixels, int width, int height, int stride, long version)
	{
		this.Pixels = pixels;
		this.Width = width;
		this.Height = height;
		this.Stride = stride;
		this.Version = version;
	}

	public void Deconstruct(out byte[] pixels, out int width, out int height, out int stride, out long version)
	{
		pixels = Pixels;
		width = Width;
		height = Height;
		stride = Stride;
		version = Version;
	}
}
