using System;

namespace Source1;

partial class MapLoader
{
	const int SurfaceNoPortal = 0x0020;

	static readonly string[] PortalPassThroughMaterials = ["lights/light_orange001"];

	/// <summary>Records which sides of world brushes reject portals.</summary>
	private static void BuildPortalSurfaceFlags( BspFile bsp, GameObject geometry, HashSet<int> brushIds )
	{
		var sides = new List<Portals.PortalSurfaceFlags.Side>();
		var brushes = new List<Portals.PortalSurfaceFlags.Brush>();
		var names = new Dictionary<int, int>();
		int Flags( int texInfo )
		{
			if ( texInfo < 0 || texInfo >= bsp.TexInfos.Length ) return 0;
			if ( names.TryGetValue( texInfo, out var cached ) ) return cached;
			var info = bsp.TexInfos[texInfo];
			var flags = (info.Flags & SurfaceNoPortal) != 0 ? Portals.PortalSurfaceFlags.NoPortal : 0;
			if ( (info.Flags & BspSurfaceFlags.SkyMask) != 0 ) flags |= Portals.PortalSurfaceFlags.PassThrough;
			try
			{
				var name = bsp.GetTexDataString( info.TexData ).Replace( '\\', '/' );
				if ( PortalPassThroughMaterials.Any( m => name.Contains( m, StringComparison.OrdinalIgnoreCase ) ) )
					flags |= Portals.PortalSurfaceFlags.PassThrough;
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
		var component = geometry.AddComponent<Portals.PortalSurfaceFlags>();
		component.Sides = sides;
		component.Brushes = brushes;
	}
}
