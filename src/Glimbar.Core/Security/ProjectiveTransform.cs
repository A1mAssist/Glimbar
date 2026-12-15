using System;
using System.Collections.Generic;

namespace Glimbar.Core.Security;

public record struct ProjectiveTransform(float ScaleX, float SkewX, float TransX, float SkewY, float ScaleY, float TransY, float Persp0, float Persp1, float Persp2)
{
	public (float X, float Y) TransformPoint(float x, float y)
	{
		float divisor = Persp0 * x + Persp1 * y + Persp2;
		return (X: (ScaleX * x + SkewX * y + TransX) / divisor, Y: (SkewY * x + ScaleY * y + TransY) / divisor);
	}

	public static ProjectiveTransform FromQuad(float width, float height, IReadOnlyList<(float X, float Y)> quad)
	{
		var topLeft = quad[0];
		var topRight = quad[1];
		var bottomRight = quad[2];
		var bottomLeft = quad[3];
		float deltaX = topLeft.X - topRight.X + bottomRight.X - bottomLeft.X;
		float deltaY = topLeft.Y - topRight.Y + bottomRight.Y - bottomLeft.Y;
		float perspectiveX, perspectiveY;
		float scaleX, scaleY, skewX, skewY;
		if (MathF.Abs(deltaX) < 1E-06f && MathF.Abs(deltaY) < 1E-06f)
		{
			scaleX = topRight.X - topLeft.X;
			skewX = bottomLeft.X - topLeft.X;
			skewY = topRight.Y - topLeft.Y;
			scaleY = bottomLeft.Y - topLeft.Y;
			perspectiveX = 0f;
			perspectiveY = 0f;
		}
		else
		{
			float rightEdgeX = topRight.X - bottomRight.X;
			float bottomEdgeX = bottomLeft.X - bottomRight.X;
			float rightEdgeY = topRight.Y - bottomRight.Y;
			float bottomEdgeY = bottomLeft.Y - bottomRight.Y;
			float determinant = rightEdgeX * bottomEdgeY - bottomEdgeX * rightEdgeY;
			perspectiveX = (deltaX * bottomEdgeY - bottomEdgeX * deltaY) / determinant;
			perspectiveY = (rightEdgeX * deltaY - deltaX * rightEdgeY) / determinant;
			scaleX = topRight.X - topLeft.X + perspectiveX * topRight.X;
			skewX = bottomLeft.X - topLeft.X + perspectiveY * bottomLeft.X;
			skewY = topRight.Y - topLeft.Y + perspectiveX * topRight.Y;
			scaleY = bottomLeft.Y - topLeft.Y + perspectiveY * bottomLeft.Y;
		}
		return new ProjectiveTransform(
			scaleX / width, skewX / height, topLeft.X,
			skewY / width, scaleY / height, topLeft.Y,
			perspectiveX / width, perspectiveY / height, 1f);
	}
}
