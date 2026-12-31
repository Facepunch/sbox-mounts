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

	const int SurfaceNoPortal = 0x0020;

	static readonly string[] PortalPassThroughMaterials = ["lights/light_orange001"];

	/// <summary>Records which sides of brushes reject portals.</summary>
	internal static void Build( BspFile bsp, GameObject geometry, IReadOnlySet<int> brushIds )
	{
		var sides = new List<Side>();
		var brushes = new List<Brush>();
		var names = new Dictionary<int, int>();
		int Flags( int texInfo )
		{
			if ( texInfo < 0 || texInfo >= bsp.TexInfos.Length ) return 0;
			if ( names.TryGetValue( texInfo, out var cached ) ) return cached;
			var info = bsp.TexInfos[texInfo];
			var flags = (info.Flags & SurfaceNoPortal) != 0 ? NoPortal : 0;
			if ( (info.Flags & BspSurfaceFlags.SkyMask) != 0 ) flags |= PassThrough;
			try
			{
				var name = bsp.GetTexDataString( info.TexData ).Replace( '\\', '/' );
				if ( PortalPassThroughMaterials.Any( m => name.Contains( m, StringComparison.OrdinalIgnoreCase ) ) )
					flags |= PassThrough;
			}
			catch ( InvalidDataException ) { }
			return names[texInfo] = flags;
		}

		foreach ( var id in brushIds )
		{
			var brush = bsp.collisionBrushes[id];
			var any = false;
			for ( var i = brush.FirstSide; i < brush.FirstSide + brush.SideCount && !any; i++ )
				any = Flags( bsp.collisionBrushSides[i].TexInfo ) != 0;
			if ( !any ) continue;
			var first = sides.Count;
			for ( var i = brush.FirstSide; i < brush.FirstSide + brush.SideCount; i++ )
			{
				var side = bsp.collisionBrushSides[i];
				var plane = bsp.Planes[side.Plane];
				sides.Add( new() { Plane = new Vector4( plane.Normal, plane.Dist ), Flags = side.Bevel != 0 ? 0 : Flags( side.TexInfo ) } );
			}
			brushes.Add( new() { FirstSide = first, SideCount = sides.Count - first } );
		}
		if ( brushes.Count == 0 ) return;
		var component = geometry.AddComponent<PortalSurfaceFlags>();
		component.Sides = sides;
		component.Brushes = brushes;
	}

	// Mounted physics hulls are slightly inset from the BSP face. Look up
	// the material in the hit model's local space, including parented panels.
	public static int At( in SceneTraceResult hit ) =>
		hit.GameObject.GetComponentInParent<PortalSurfaceFlags>()?.Find( hit.HitPosition, hit.Normal ) ?? 0;

	int Find( Vector3 point, Vector3 normal )
	{
		// VPhysics insets the hull half a unit. Allow for transform rounding.
		const float faceTolerance = 0.501f;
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
				if ( distance > faceTolerance ) inside = false;
				else if ( MathF.Abs( distance ) <= faceTolerance && Vector3.Dot( n, direction ) > 0.99f ) match = i;
			}
			if ( inside && match >= 0 && Sides[match].Flags != 0 ) return Sides[match].Flags;
		}
		return 0;
	}
}
