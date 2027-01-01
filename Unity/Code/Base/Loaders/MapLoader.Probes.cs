namespace Unity;

/// <summary>Reflection probes, and volumes of the light probes a level bakes.</summary>
partial class MapLoader
{
	void AddProbe( SceneNode node, ReflectionProbeData data )
	{
		if ( !data.IsEnabled || data.Texture.IsNull ) return;
		// A probe's cube map faces along Unity's axes, which are ours mirrored, hence the negative scale. Its boxes turn with
		// its object but the cube map doesn't: HDRP captures cube probes facing the world's axes. So a turned probe is
		// turned here too, and its cube map turned back.
		var axes = Rotation.LookAt( Vector3.Left, Vector3.Backward );
		node.World.TryDecompose( out var placed );
		var turn = axes.Inverse * placed.Rotation * axes;
		bool turned = MathF.Abs( turn.w ) < 0.99999f;
		var texture = turned ? Host.TurnedProbe( data.Texture, turn ) : null;
		if ( texture is null ) turned = false;
		texture ??= Host.LoadTexture( data.Texture );
		if ( texture is null ) return;
		var go = new GameObject( true, node.Name )
		{
			WorldTransform = new( node.World.Transform( Vector3.Zero ), turned ? placed.Rotation * axes : axes, -1 )
		};
		var probe = go.AddComponent<EnvmapProbe>( false );
		probe.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
		probe.Texture = texture;
		probe.TintColor = Color.White * data.Intensity * Host.ProbeScale( title );
		probe.Projection = data.HasParallax ? SceneCubemap.ProjectionMode.Box : SceneCubemap.ProjectionMode.Sphere;
		probe.Bounds = BBox.FromPositionAndSize( data.Center * Space.Scale, data.Size * Space.Scale );
		probe.Feathering = Math.Max( data.BlendDistance * Space.Scale, 1 );
		probe.Priority = data.Importance;
		probe.Enabled = true;
	}

	/// <summary>Volumes of the level's baked probes, a fine one and a coarse one, each with the handshake its batches use.</summary>
	List<(BBox Bounds, int Handshake)> BuildProbes()
	{
		if ( Host.LightProbes( level, title ) is not { } baked ) return [];
		var data = new LightProbeData( baked.Probes );
		if ( data.Positions.Length == 0 ) return [];
		var points = data.Positions.Select( p => Space.Position( p - baked.Origin ) ).ToArray();
		float scale = Host.ProbeScale( title );
		var parent = new GameObject( true, "Light probes" );
		var volumes = new List<(BBox, int)>();
		foreach ( var (share, cells, handshake) in new[] { (0.9f, 800_000, 2), (0.99f, 250_000, 1) } )
		{
			var bounds = Spread( points, share ).Grow( 4 * Space.Scale );
			var size = bounds.Size;
			float cell = MathF.Max( Space.Scale, MathF.Cbrt( size.x * size.y * size.z / cells ) );
			int width = (int)MathF.Ceiling( size.x / cell ), height = (int)MathF.Ceiling( size.y / cell ), depth = (int)MathF.Ceiling( size.z / cell );
			bounds = new BBox( bounds.Mins, bounds.Mins + new Vector3( width, height, depth ) * cell );
			var texture = Texture.CreateVolume( width, height, depth * 6, ImageFormat.RGBA16161616F ).WithName( $"{title} probes {handshake}" )
				.WithData( data.AmbientCube( bounds, width, height, depth, baked.Origin, scale ) ).Finish();
			// Static batches find a volume by its handshake. Everything else uses one with none that it's inside.
			foreach ( int key in new[] { handshake, 0 } )
			{
				var go = new GameObject( false, $"Light probes {handshake}" ) { Parent = parent };
				var volume = go.AddComponent<LightProbeVolume>();
				volume.Bounds = bounds;
				volume.Texture = texture;
				volume.Handshake = key;
				volume.Priority = handshake;
				go.Enabled = true;
			}
			volumes.Add( (bounds, handshake) );
		}
		return volumes;
	}

	/// <summary>The box around the middle <paramref name="share"/> of the points along each axis.</summary>
	static BBox Spread( Vector3[] points, float share )
	{
		float Quantile( Func<Vector3, float> axis, float q )
		{
			var values = points.Select( axis ).Order().ToArray();
			return values[(int)(q * (values.Length - 1))];
		}
		float low = (1 - share) / 2, high = 1 - low;
		return new BBox( new Vector3( Quantile( p => p.x, low ), Quantile( p => p.y, low ), Quantile( p => p.z, low ) ),
			new Vector3( Quantile( p => p.x, high ), Quantile( p => p.y, high ), Quantile( p => p.z, high ) ) );
	}
}
