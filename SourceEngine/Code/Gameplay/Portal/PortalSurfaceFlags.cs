using System;

namespace Source1.Portals;

/// <summary>
/// Records brush sides that reject portals
/// and Portal's pass-through materials. Collision doesn't keep materials, so placement asks this which brush side
/// a point is on, as Portal reads the hit surface's flags.
/// </summary>
[Hide]
public sealed class PortalSurfaceFlags : Component
{
	public const int NoPortal = 1, PassThrough = 2;

	public struct Side
	{
		/// <summary>Normal and distance, in this object's space.</summary>
		public Vector4 Plane { get; set; }
		public int Flags { get; set; }
	}

	public struct Brush
	{
		public int FirstSide { get; set; }
		public int SideCount { get; set; }
	}

	[Property] public List<Side> Sides { get; set; } = [];
	[Property] public List<Brush> Brushes { get; set; } = [];

	/// <summary>The flags of the brush side at a point on a surface facing <paramref name="normal"/>, from every map in the scene.</summary>
	public static int At( Scene scene, Vector3 point, Vector3 normal )
	{
		var flags = 0;
		foreach ( var map in scene.GetAllComponents<PortalSurfaceFlags>() )
			flags |= map.Find( point, normal );
		return flags;
	}

	int Find( Vector3 point, Vector3 normal )
	{
		var local = WorldTransform.PointToLocal( point );
		var direction = WorldRotation.Inverse * normal;
		foreach ( var brush in Brushes )
		{
			var match = -1;
			var inside = true;
			for ( var i = brush.FirstSide; i < brush.FirstSide + brush.SideCount && inside; i++ )
			{
				var plane = Sides[i].Plane;
				var n = new Vector3( plane.x, plane.y, plane.z );
				var distance = Vector3.Dot( n, local ) - plane.w;
				if ( distance > 0.5f ) inside = false;
				else if ( MathF.Abs( distance ) <= 0.5f && Vector3.Dot( n, direction ) > 0.99f ) match = i;
			}
			if ( inside && match >= 0 && Sides[match].Flags != 0 ) return Sides[match].Flags;
		}
		return 0;
	}
}
