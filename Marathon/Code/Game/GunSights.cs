using Marathon.Formats;

namespace Marathon.Game;

/// <summary>
/// Where a gun's line of sight runs, in the gun's own space. The aiming clips hold every long gun
/// at one spot and every pistol at another, whatever sights it carries, and no per-sight offset
/// has been found in the game data, so the line is measured from the real sight on its real
/// mounting point: through the middle of an optic's lens, or the lowest gap in iron sights.
/// </summary>
internal static class GunSights
{
	static readonly Dictionary<(string, string), Vector3> cache = new();

	/// <summary>A point on the sight line, in inches (its x is where the sight mounts).</summary>
	internal static Vector3 Line( GunRecord record, string gunModel )
	{
		var key = (record.Markers.ToString(), gunModel);
		if ( cache.TryGetValue( key, out var line ) ) return line;
		var mount = MarathonMount.Current;
		if ( mount is null ) return default;
		try
		{
			var skeleton = TigerSkeleton.Read( mount.ReadTag( record.Skeleton ) );
			var markers = mount.Markers( record );
			var triangles = new List<(Vector3 a, Vector3 b, Vector3 c)>();
			var at = GunRig.RestMarker( skeleton, markers, Socket.Scope ) ?? new Transform( new Vector3( 0, 0, 5 ) );
			uint sight = record.Attachments.FirstOrDefault( a => a.Socket == Socket.Scope ).Model;
			float top;
			if ( sight != 0 && Lens( mount, sight ) is { } lens )
			{
				var middle = at.PointToWorld( lens );
				return cache[key] = middle;
			}
			if ( sight != 0 )
			{
				Read( mount, sight, at, triangles );
				top = triangles.Count > 0 ? triangles.Max( t => MathF.Max( t.a.z, MathF.Max( t.b.z, t.c.z ) ) ) : at.Position.z;
			}
			else
			{
				Read( mount, Convert.ToUInt32( gunModel, 16 ), Transform.Zero, triangles );
				top = triangles.Count > 0 ? triangles.Max( t => MathF.Max( t.a.z, MathF.Max( t.b.z, t.c.z ) ) ) : at.Position.z;
			}
			// Every sight with a lens puts it exactly on the gun's centre line, even where the mount is to one side.
			const float y = 0;

			float? from = null, to = null;
			for ( float z = top - 3f; z <= top + 0.1f; z += 0.03f )
			{
				if ( z < at.Position.z + 0.15f ) continue;
				if ( !triangles.Any( t => Covers( t, y, z ) ) ) from ??= z;
				else if ( from is not null ) { to = z; break; }
			}
			float height = from is null ? top : to is null ? from.Value + 0.05f : (from.Value + to.Value) * 0.5f;
			return cache[key] = new Vector3( at.Position.x, y, height );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Marathon: sight line for {gunModel}: {e.Message}" );
			return cache[key] = new Vector3( 0, 0, 6.5f );
		}
	}

	/// <summary>The middle of an optic's lens in its own space (inches); null for open sights.</summary>
	static Vector3? Lens( MarathonMount mount, uint sight )
	{
		var model = GearModel.Read( mount.ReadTag( sight ) );
		foreach ( var mesh in model.Meshes )
		{
			var vb0 = mount.ReadTagData( mesh.VertexBuffers[0] );
			var ib = mount.ReadTagData( mesh.IndexBuffer );
			if ( vb0 is null || ib is null ) continue;
			bool wide = BufferHeader.Is32Bit( mount.ReadTag( mesh.IndexBuffer ) );
			if ( GearModelLoader.Lens( model, mesh, vb0, ib, wide ) is { } lens ) return lens.Center;
		}
		return null;
	}

	/// <summary>Whether the triangle, seen along the barrel, covers the point.</summary>
	static bool Covers( (Vector3 a, Vector3 b, Vector3 c) t, float y, float z )
	{
		float Side( Vector3 p, Vector3 q ) => (q.y - p.y) * (z - p.z) - (q.z - p.z) * (y - p.y);
		float d1 = Side( t.a, t.b ), d2 = Side( t.b, t.c ), d3 = Side( t.c, t.a );
		return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
	}

	static void Read( MarathonMount mount, uint tag, Transform place, List<(Vector3, Vector3, Vector3)> triangles )
	{
		var model = GearModel.Read( mount.ReadTag( tag ) );
		foreach ( var mesh in model.Meshes )
		{
			var vb0 = mount.ReadTagData( mesh.VertexBuffers[0] );
			var ib = mount.ReadTagData( mesh.IndexBuffer );
			if ( vb0 is null || ib is null ) continue;
			bool wide = BufferHeader.Is32Bit( mount.ReadTag( mesh.IndexBuffer ) );
			int n = vb0.Length / 24;
			foreach ( var part in mesh.Parts )
			{
				if ( !part.IsDrawn ) continue;
				var idx = GearModelLoader.Triangles( ib, wide, part );
				Vector3 P( int i ) => place.PointToWorld( GearModelLoader.ReadVertex( model, vb0, null, i ).Position );
				for ( int i = 0; i + 2 < idx.Count; i += 3 )
					if ( idx[i] < n && idx[i + 1] < n && idx[i + 2] < n ) triangles.Add( (P( idx[i] ), P( idx[i + 1] ), P( idx[i + 2] )) );
			}
		}
	}
}
