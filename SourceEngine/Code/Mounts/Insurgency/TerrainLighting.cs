using System;

namespace Source1.Insurgency;

public sealed partial class Mount
{
	private readonly record struct LightingBounds( Vector3 Origin, BBox Hull );

	private void AdjustTerrainLighting( string path, BspFile bsp )
	{
		if ( bsp.lightingDisplacements.Count == 0 || bsp.StaticProps.Length == 0 ) return;

		// Vertical rays never change X. Keep every overlapping strip, including both edges.
		// Clamping only affects candidate counts. Intersects still tests the original bounds.
		const int stripCount = 128;
		static int Strip( float x ) => (int)Math.Clamp( MathF.Floor( x / 256 ) + stripCount / 2, 0, stripCount - 1 );
		var strips = new List<BspFile.LightingDisplacement>[stripCount];
		foreach ( var disp in bsp.lightingDisplacements )
		{
			var face = bsp.Faces[disp.Face];
			if ( (bsp.DispInfos[face.DispInfo].Contents & BspContents.OpaqueMask) == 0 ) continue;
			if ( bsp.Planes[face.PlaneNum].Normal.z * (face.Side == 0 ? 1 : -1) <= 0 ) continue;
			var last = Strip( disp.Bounds.Maxs.x );
			for ( int i = Strip( disp.Bounds.Mins.x ); i <= last; i++ )
				(strips[i] ??= []).Add( disp );
		}

		var root = GetMapPakRoot( path );
		var headers = new Dictionary<string, LightingBounds?>( StringComparer.OrdinalIgnoreCase );
		foreach ( ref var prop in bsp.StaticProps.AsSpan() )
		{
			// Respect explicit lighting origins and models with attachments.
			if ( (prop.StaticPropFlags & 2) != 0 || prop.Scale <= 0 ) continue;
			if ( !headers.TryGetValue( prop.Model, out var header ) )
				headers[prop.Model] = header = ReadLightingHeader( prop.Model, root );
			if ( header is not { } mdl ) continue;

			var transform = new Transform( prop.Position, Rotation.From( prop.Angles ), prop.Scale );
			var origin = transform.PointToWorld( mdl.Origin );
			if ( strips[Strip( origin.x )] is not { } candidates ) continue;
			var bounds = mdl.Hull.Transform( transform );
			var rise = bounds.Maxs.z - origin.z;
			if ( !float.IsFinite( rise ) || rise <= 1 ) continue;

			// Only lift a buried sample through upward-facing terrain inside the prop.
			var delta = Vector3.Up * rise;
			float closest = 1;
			foreach ( var disp in candidates )
			{
				if ( !BspFile.Intersects( disp.Bounds, origin, delta, closest ) ) continue;
				for ( int i = 0; i < disp.Indices.Length; i += 3 )
				{
					var a = disp.Positions[disp.Indices[i]];
					var b = disp.Positions[disp.Indices[i + 1]];
					var c = disp.Positions[disp.Indices[i + 2]];
					if ( BspFile.Triangle( origin, delta, a, b, c, out var fraction, out _ ) )
						closest = Math.Min( closest, fraction );
				}
			}
			var lift = rise * closest + 1;
			if ( lift < rise )
				prop = prop with { LightingOrigin = origin + Vector3.Up * lift, StaticPropFlags = prop.StaticPropFlags | 2u };
		}
	}

	private LightingBounds? ReadLightingHeader( string name, string root )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return null;
		try
		{
			if ( !TryOpenContentFile( name.Replace( '\\', '/' ), root, out var stream ) ) return null;
			using ( stream )
			{
				var h = LumpReader<MdlFile.Header>.ReadSingleFromStream( stream );
				if ( h.Id != 0x54534449 || h.Version is < 44 or > 49 || h.NumLocalAttachments > 0 ) return null;
				return new LightingBounds( h.IllumPosition, new BBox( h.HullMin, h.HullMax ) );
			}
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{name}: skipped terrain lighting adjustment: {e.Message}" );
			return null;
		}
	}
}
