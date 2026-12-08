using Sandbox;
using System;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	static bool AddPhysics( ModelBuilder builder, UnrealMeshPhysics shapes, float unitsToInches )
	{
		float scale = 50 * unitsToInches; // One Karma unit spans 50 Unreal units.
		foreach ( var sphere in shapes.Spheres )
			builder.AddCollisionSphere( sphere.Radius * scale, ToEngine( sphere.Frame.Origin ) * scale );

		foreach ( var box in shapes.Boxes )
			builder.AddCollisionBox( box.Size * (scale * 0.5f), ToEngine( box.Frame.Origin ) * scale,
				Rotation.LookAt( ToEngine( box.Frame.X ), ToEngine( box.Frame.Z ) ) );

		// Use the same 16-sided hull as the engine's cylinder collider.
		Span<Vector3> ring = stackalloc Vector3[32];
		foreach ( var cylinder in shapes.Cylinders )
		{
			var frame = cylinder.Frame;
			var end = frame.Z * (cylinder.Height * 0.5f);
			for ( int i = 0; i < ring.Length / 2; i++ )
			{
				var (sin, cos) = MathF.SinCos( i * (MathF.Tau / 16) );
				var point = frame.Origin + cylinder.Radius * (frame.X * cos + frame.Y * sin);
				ring[i * 2] = ToEngine( point - end ) * scale;
				ring[i * 2 + 1] = ToEngine( point + end ) * scale;
			}
			builder.AddCollisionHull( ring );
		}
		foreach ( var hull in shapes.Hulls )
		{
			var frame = hull.Frame;
			var points = hull.Points.AsSpan();
			foreach ( ref var point in points )
				point = ToEngine( frame.Origin + frame.X * point.x + frame.Y * point.y + frame.Z * point.z ) * scale;
			builder.AddCollisionHull( points );
		}
		return shapes.Spheres.Length + shapes.Boxes.Length + shapes.Cylinders.Length + shapes.Hulls.Length > 0;
	}
}
