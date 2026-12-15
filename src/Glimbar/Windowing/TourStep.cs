using System;
using System.Windows;

namespace Glimbar.Windowing;

internal sealed record TourStep
{
	public Func<Rect> Spot { get; set; }

	public string Title { get; set; }

	public string Body { get; set; }

	public Action? OnShow { get; set; }

	public TourStep(Func<Rect> spot, string title, string body, Action? onShow = null)
	{
		this.Spot = spot;
		this.Title = title;
		this.Body = body;
		this.OnShow = onShow;
	}

	public void Deconstruct(out Func<Rect> spot, out string title, out string body, out Action? onShow)
	{
		spot = Spot;
		title = Title;
		body = Body;
		onShow = OnShow;
	}
}
