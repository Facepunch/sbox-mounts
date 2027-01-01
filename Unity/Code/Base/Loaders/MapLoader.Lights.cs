namespace Unity;

/// <summary>Lights, made to fall off, shade and shadow as Unity's do.</summary>
partial class MapLoader
{
	/// <summary>
	/// Each shadowed light's place, a spot's direction, and its shadow near plane. Unity leaves what's nearer out of that
	/// light's shadows. Ours can't for one light, so what's wholly that near casts none.
	/// </summary>
	readonly List<(Vector3 Position, Vector3? Forward, float Near)> nearPlanes = [];

	void FindNearPlanes( SceneNode root )
	{
		foreach ( var node in root.Active() )
			foreach ( var component in node.Components )
			{
				if ( component.Class != ClassId.Light ) continue;
				var light = LightData.Read( component ).For( node );
				if ( !light.IsEnabled || light.IsBaked || !light.HasShadows || light.ShadowNearPlane <= 0 || light.Type == LightData.Directional ) continue;
				node.World.TryDecompose( out var transform );
				bool spot = light.Type == LightData.Spot || light.Shape is LightData.Rectangle or LightData.Disc;
				nearPlanes.Add( (new Vector3( node.World.M41, node.World.M42, node.World.M43 ), spot ? transform.Rotation.Forward : null, light.ShadowNearPlane * Space.Scale) );
			}
	}

	bool InsideNearPlane( BBox bounds ) => nearPlanes.Any( l => bounds.Corners.All( c =>
	{
		var d = c - l.Position;
		return l.Forward is { } forward
			? Vector3.Dot( d, forward ) < l.Near && d.Length < 2 * l.Near
			: MathF.Max( MathF.Abs( d.x ), MathF.Max( MathF.Abs( d.y ), MathF.Abs( d.z ) ) ) < l.Near;
	} ) );

	/// <summary>
	/// How one of our lights falls off to stand in for a Unity light: its colour is scaled by the peak, and it falls off as
	/// min(1, 1/(linear·d + square·d²) − 1/(linear·range + square·range²)), d in metres, to nothing at its range.
	/// </summary>
	readonly record struct LightFalloff( float Peak, float Linear, float Square, float Range )
	{
		public void Apply( PointLight light )
		{
			light.Attenuation = Square * 10000 / (Space.Scale * Space.Scale);
			light.LinearAttenuation = Linear / Space.Scale;
			light.Radius = Range * Space.Scale;
		}

		public void Apply( SpotLight light )
		{
			light.Attenuation = Square * 10000 / (Space.Scale * Space.Scale);
			light.Radius = Range * Space.Scale;
		}
	}

	/// <summary>
	/// HDRP's 1/(d² + r²) falloff, windowed by (1 − (d/R)⁴)², fitted in stops for each r/R. A row is r/R, the linear term
	/// times r, the squared term, the peak times r², and the range as a share of R.
	/// </summary>
	static readonly float[][] PointFalloff =
	[
		[0, 0.866f, 0.71f, 0.804f, 0.972f],
		[0.05f, 0.742f, 0.605f, 0.786f, 0.972f],
		[0.1f, 0.845f, 0.528f, 0.814f, 0.972f],
		[0.15f, 0.876f, 0.494f, 0.842f, 0.972f],
		[0.2f, 0.896f, 0.457f, 0.86f, 0.972f],
		[0.25f, 0.88f, 0.424f, 0.856f, 0.972f],
		[0.3f, 0.873f, 0.403f, 0.865f, 0.972f],
		[0.4f, 0.86f, 0.393f, 0.879f, 0.972f],
		[0.5f, 0.862f, 0.372f, 0.886f, 0.973f],
		[0.6f, 0.842f, 0.43f, 0.897f, 0.973f],
		[0.8f, 0.921f, 0.44f, 0.923f, 0.974f],
		[1, 1.023f, 0.402f, 0.937f, 0.974f],
		[1.5f, 1.277f, 0.603f, 0.959f, 0.975f]
	];

	/// <summary>The same for spot lights, which have no linear term: on average within 0.22 stops, too bright a third of the way out.</summary>
	static readonly float[][] SpotFalloff =
	[
		[0, 0, 0.74f, 0.8f, 0.972f],
		[0.05f, 0, 0.626f, 0.671f, 0.972f],
		[0.1f, 0, 0.644f, 0.669f, 0.973f],
		[0.15f, 0, 0.714f, 0.714f, 0.973f],
		[0.2f, 0, 0.781f, 0.743f, 0.973f],
		[0.25f, 0, 0.838f, 0.761f, 0.973f],
		[0.3f, 0, 0.914f, 0.785f, 0.973f],
		[0.4f, 0, 1.067f, 0.82f, 0.973f],
		[0.5f, 0, 1.242f, 0.844f, 0.974f],
		[0.6f, 0, 1.446f, 0.867f, 0.974f],
		[0.8f, 0, 1.935f, 0.898f, 0.975f],
		[1, 0, 2.554f, 0.921f, 0.976f],
		[1.5f, 0, 4.647f, 0.95f, 0.977f]
	];

	/// <summary>How a light falls off: built-in ones as 1/d² up to their strength at a metre, high definition ones as fitted.</summary>
	static LightFalloff FalloffOf( LightData data, bool spot )
	{
		if ( (!data.IsHighDefinition && data.Shape == LightData.Punctual) || data.Range <= 0 ) return new( 1, 0, 1, data.Range );
		float radius = data.Shape == LightData.Punctual ? MathF.Max( data.ShapeRadius, 0.1f ) : 0.1f;
		var table = spot ? SpotFalloff : PointFalloff;
		float ratio = Math.Min( radius / data.Range, table[^1][0] );
		int row = 1;
		while ( row < table.Length - 1 && table[row][0] < ratio ) row++;
		var (low, high) = (table[row - 1], table[row]);
		float t = Math.Clamp( (ratio - low[0]) / (high[0] - low[0]), 0, 1 );
		float Lerp( int column ) => low[column] + (high[column] - low[column]) * t;
		return new( Lerp( 3 ) / (radius * radius), Lerp( 1 ) / radius, Lerp( 2 ) / (radius * radius), Lerp( 4 ) * data.Range );
	}

	/// <summary>Which terms a light lights, as its high definition data says.</summary>
	static Light.LightContribution ContributionOf( LightData data ) =>
		(data.AffectsDiffuse ? Light.LightContribution.Diffuse | Light.LightContribution.Transmissive : 0)
		| (data.AffectsSpecular ? Light.LightContribution.Specular : 0);

	/// <summary>The linear colour of light at a temperature in kelvin, brightest channel one (Tanner Helland's fit to the blackbody curve).</summary>
	static Vector4 Blackbody( float kelvin )
	{
		float t = Math.Clamp( kelvin, 1000, 40000 ) / 100;
		float r = t <= 66 ? 255 : 329.698727446f * MathF.Pow( t - 60, -0.1332047592f );
		float g = t <= 66 ? 99.4708025861f * MathF.Log( t ) - 161.1195681661f : 288.1221695283f * MathF.Pow( t - 60, -0.0755148492f );
		float b = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231f * MathF.Log( t - 10 ) - 305.0447927307f;
		var srgb = new Color( Math.Clamp( r, 0, 255 ) / 255, Math.Clamp( g, 0, 255 ) / 255, Math.Clamp( b, 0, 255 ) / 255 ).ToLinear();
		float peak = Math.Max( srgb.x, Math.Max( srgb.y, srgb.z ) );
		return new Vector4( srgb.x / peak, srgb.y / peak, srgb.z / peak, 1 );
	}

	void AddLight( SceneNode node, LightData data, GameObject owner )
	{
		// Baked lights are only in lightmaps, so they do nothing by themselves.
		if ( !data.IsEnabled || data.IsBaked ) return;
		var go = Place( node, owner, node.Name );
		var color = data.Color.ToLinear();
		if ( data.Temperature is { } kelvin ) color *= Blackbody( kelvin );
		// An area light's intensity is its luminance. Ahead of a rectangle or disc, it's as bright as a point light of that
		// times its area. A tube gives off as much light as a point of that times its length.
		var size = data.AreaSize;
		float intensity = data.Shape switch
		{
			LightData.Rectangle => data.Intensity * size.x * size.y,
			LightData.Disc => data.Intensity * MathF.PI * size.x * size.x,
			LightData.Tube => data.Intensity * size.x,
			_ => data.Intensity
		};
		var linear = new Color( color.x, color.y, color.z ) * intensity * data.Dimmer * Host.LightScale( title );
		bool panel = data.Shape is LightData.Rectangle or LightData.Disc;
		var falloff = FalloffOf( data, data.Type == LightData.Spot || panel );
		Light light;
		switch ( data.Type )
		{
			case LightData.Directional:
				light = go.AddComponent<DirectionalLight>();
				break;
			case LightData.Spot:
			case var _ when panel:
				var spot = go.AddComponent<SpotLight>();
				falloff.Apply( spot );
				// A panel lights the whole half of the world in front of it, dimming towards its edge.
				spot.ConeOuter = panel ? 89 : data.SpotAngle / 2;
				spot.ConeInner = panel ? 0 : data.InnerSpotAngle / 2;
				// Ours fade linearly to the outer edge, without a cookie; theirs fade smoothly, and the cookie multiplies that.
				if ( !panel && data.IsHighDefinition ) spot.Cookie = Host.SpotCookie( data.Cookie, data.Ies, spot.ConeOuter, spot.ConeInner );
				light = spot;
				break;
			case var _ when data.Shape == LightData.Tube:
				AddTube( go, data, linear, size.x );
				return;
			default:
				var point = go.AddComponent<PointLight>();
				falloff.Apply( point );
				light = point;
				break;
		}
		light.LightColor = data.Type == LightData.Directional ? linear : linear * falloff.Peak;
		light.Shadows = data.HasShadows;
		light.Contribution = ContributionOf( data );
	}

	/// <summary>
	/// A tube as a row of point lights along Unity's X, fewer if they cast shadows. HDRP lights a surface by L/d, and a row
	/// of points by 2L/(πd), so the row gets π/2 more.
	/// </summary>
	static void AddTube( GameObject go, LightData data, Color linear, float length )
	{
		int parts = Math.Clamp( (int)MathF.Round( length / TubeSpacing ), 1, data.HasShadows ? 3 : 8 );
		var falloff = FalloffOf( data, false );
		for ( int i = 0; i < parts; i++ )
		{
			var part = go;
			if ( parts > 1 )
			{
				// Unity's X axis is our right, which is local -Y.
				part = new GameObject( true, $"{go.Name} {i + 1}" ) { Parent = go };
				part.LocalPosition = new Vector3( 0, -length * Space.Scale * ((i + 0.5f) / parts - 0.5f), 0 );
			}
			var point = part.AddComponent<PointLight>();
			falloff.Apply( point );
			point.LightColor = linear * (falloff.Peak * MathF.PI / 2 / parts);
			point.Shadows = data.HasShadows;
			point.Contribution = ContributionOf( data );
		}
	}

	/// <summary>How far apart, in metres, a tube's point lights may be.</summary>
	const float TubeSpacing = 0.6f;
}
