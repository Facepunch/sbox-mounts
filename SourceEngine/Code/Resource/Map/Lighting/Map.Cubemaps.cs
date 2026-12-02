namespace Source1;

partial class MapLoader
{
	private void BuildCubemaps( BspFile bsp, GameObject world )
	{
		if ( bsp.Models.Length == 0 || bsp.Cubemaps.Length == 0 ) return;
		var seen = new HashSet<Vector3>();
		var samples = new List<(Vector3 Origin, Texture Texture)>();
		var map = System.IO.Path.GetFileNameWithoutExtension( FullPath );
		foreach ( var (x, y, z, _) in bsp.Cubemaps )
		{
			var stem = $"materials/maps/{map}/c{x}_{y}_{z}";
			var path = stem + ".vtf";
			if ( bsp.Hdr && Host.GetContentPath( stem + ".hdr.vtf", ContentRoot ) is not null )
				path = stem + ".hdr.vtf";
			if ( Host.GetContentPath( path, ContentRoot ) is null ) continue;
			var texture = Host.GetSourceTexture( path, ContentRoot );
			if ( texture.FaceCount < 6 ) continue;
			var origin = new Vector3( x, y, z );
			if ( seen.Add( origin ) ) samples.Add( (origin, texture.GetFrame( 0 )) );
		}

		if ( samples.Count == 0 ) return;
		var bounds = new BBox( bsp.Models[0].Mins, bsp.Models[0].Maxs );
		foreach ( var sample in samples ) bounds = bounds.AddPoint( sample.Origin );
		AddVolumes( samples, bounds );

		// Source stores sample points. Partition the map into bounded native probe volumes.
		void AddVolumes( List<(Vector3 Origin, Texture Texture)> points, BBox region )
		{
			if ( points.Count == 1 )
			{
				var (origin, texture) = points[0];
				var obj = new GameObject( false, $"env_cubemap {origin}" ) { Parent = world, LocalPosition = origin };
				var probe = obj.AddComponent<EnvmapProbe>();
				probe.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
				probe.Projection = SceneCubemap.ProjectionMode.Sphere;
				probe.Texture = texture;
				probe.Bounds = new BBox( region.Mins - origin, region.Maxs - origin );
				probe.Feathering = 0;
				obj.Enabled = true;
				return;
			}

			var extent = new BBox( points[0].Origin, points[0].Origin );
			foreach ( var point in points ) extent = extent.AddPoint( point.Origin );
			var size = extent.Size;
			var axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
			points.Sort( (a,b) => a.Origin[axis].CompareTo( b.Origin[axis] ) );
			var middle = points.Count / 2;
			// Split between distinct coordinates even when several probes lie on the same grid line.
			var boundary = middle;
			while ( boundary < points.Count && points[boundary - 1].Origin[axis] == points[boundary].Origin[axis] ) boundary++;
			if ( boundary == points.Count )
				while ( points[middle - 1].Origin[axis] == points[middle].Origin[axis] ) middle--;
			else middle = boundary;
			var split = (points[middle - 1].Origin[axis] + points[middle].Origin[axis]) * 0.5f;
			var high = region.Maxs;
			var low = region.Mins;
			high[axis] = low[axis] = split;
			AddVolumes( points.GetRange( 0, middle ), new BBox( region.Mins, high ) );
			AddVolumes( points.GetRange( middle, points.Count - middle ), new BBox( low, region.Maxs ) );
		}
	}
}
