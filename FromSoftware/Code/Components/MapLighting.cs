using System;

namespace FromSoftware;

/// <summary>
/// Lights a map with the game's own cube maps. The whole view uses those that belong to the ground someone is on.
/// </summary>
[Title( "Map Lighting" ), Category( "Dark Souls: Remastered" )]
public sealed class MapLighting : Component, Component.ExecuteInEditor
{
	/// <summary>Where the light was captured, and the start of the names of its cube maps.</summary>
	public struct Capture
	{
		/// <summary>What the ground calls it.</summary>
		public int Index { get; set; }
		public Vector3 Position { get; set; }
		public string Folder { get; set; }
		public string Place { get; set; }
	}

	/// <summary>What each place has: diffuse light, and what smooth and rough surfaces reflect.</summary>
	internal static readonly (string Kind, int Level)[] CubeMaps = [("GI_EnvDif", 0), ("GI_EnvSpc", 3), ("GI_EnvSpc", 5)];

	static readonly string[] Attributes = ["DsrDiffuse", "DsrSmooth", "DsrRough"];

	internal static string CubeName( string place, (string Kind, int Level) cube ) => $"{cube.Kind}_{place}_{cube.Level}";

	/// <summary>How long one place takes to change to the next, in seconds, and how much closer that has to be to not go back and forth.</summary>
	const float FadeTime = 0.7f, Margin = 20;

	/// <summary>The game's shadows end a few metres away. Some of the rest is kept, or distant things seem to float.</summary>
	const float DistantShadow = 0.45f;

	/// <summary>The small picture that shows how bright the view is, and how often it is taken.</summary>
	const int MeterWidth = 48, MeterHeight = 27;
	const float MeterInterval = 0.25f;

	/// <summary>How much stronger the shader makes baked light.</summary>
	const float BakedStrength = 1.7f;

	/// <summary>How much of the picture has to be walls and ground to tell their light. With less it stays as it was.</summary>
	const float FewestWalls = 0.05f;

	[Property, Hide] public List<Capture> Captures { get; set; } = [];
	[Property, Hide] public string Map { get; set; }
	[Property, Hide] public AreaLight Area { get; set; }

	/// <summary>For everything that does not have its own.</summary>
	[Property, Hide] public SurfaceLight Surface { get; set; }

	/// <summary>Makes everything brighter or darker than the settings of the game.</summary>
	[Property] public float Exposure { get; set; } = 1;

	/// <summary>What the light in the view is multiplied with now.</summary>
	internal float CurrentExposure { get; private set; } = 1;

	Capture? from, to;
	Texture[] fromCubes = [], toCubes = [];
	float blend, adapted, measured;

	/// <summary>The baked light of the walls and ground in view, now and as last measured.</summary>
	float wallLight, measuredWallLight;
	AreaLight view;
	Texture meter;
	TimeUntil nextMeter;

	protected override void OnEnabled()
	{
		from = to = null;
		blend = 1;
		view = Area;
		adapted = measured = MathF.Sqrt( Area.Darkest * Area.Brightest );
		wallLight = measuredWallLight = 0;
	}

	/// <summary>Whether another map gives the light now.</summary>
	[Property, Hide] public bool IsWaiting { get; set; }

	/// <summary>With several maps next to each other, sun, reflections and light are those of the one someone is in.</summary>
	internal void TakeTurn( bool isMine )
	{
		if ( IsWaiting == !isMine ) return;
		IsWaiting = !isMine;
		foreach ( var other in GameObject.Parent.Children )
			if ( other.Name is "sun" or "ambient" or "reflections" or "view" ) other.Enabled = isMine;
	}

	protected override void OnDisabled()
	{
		Scene?.RenderAttributes.Set( "DsrLit", 0f );
		meter?.Dispose();
		meter = null;
	}

	protected override void OnUpdate()
	{
		if ( IsWaiting || Captures.Count == 0 || Application.IsHeadless ) return;
		var ground = Scene.GetSystem<MapView>()?.Ground;
		MoveOn( ground );
		Adapt( ground );
		Apply( Scene.RenderAttributes );
	}

	/// <summary>Fades to the place that belongs to the ground, or is closest where the ground does not name one.</summary>
	void MoveOn( MapGround ground )
	{
		if ( blend < 1 )
		{
			blend = MathF.Min( 1, blend + Time.Delta / FadeTime );
			return;
		}

		(from, fromCubes) = (to, toCubes);
		var eye = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : WorldPosition;
		var named = ground.IsValid() ? Captures.FindIndex( x => x.Index == ground.Capture ) : -1;
		var wanted = named >= 0 ? Captures[named] : Captures.MinBy( x => x.Position.DistanceSquared( eye ) );
		if ( to is { } old && (wanted.Place == old.Place || named < 0 && wanted.Position.Distance( eye ) > old.Position.Distance( eye ) - Margin) ) return;
		(to, toCubes, blend) = (wanted, [.. CubeMaps.Select( x => Load( wanted, x ) )], 0);
		if ( from is null ) (from, fromCubes) = (to, toCubes);
	}

	/// <summary>Adapts to how bright the view is, within the limits of the ground.</summary>
	void Adapt( MapGround ground )
	{
		if ( nextMeter )
		{
			nextMeter = MeterInterval;
			Measure();
		}

		if ( ground.IsValid() && ground.Area.Key > 0 ) view = view.Towards( ground.Area, (Time.Delta * 2).Clamp( 0, 1 ) );
		var step = 1 - MathF.Exp( -Time.Delta * MathF.Max( 1, view.AdaptSpeed ) );
		adapted = adapted.LerpTo( measured, step );
		wallLight = wallLight.LerpTo( measuredWallLight, step );
		CurrentExposure = view.ExposureFor( adapted ) * Exposure;
	}

	void Measure()
	{
		if ( !Scene.Camera.IsValid() ) return;
		meter ??= Texture.CreateRenderTarget().WithSize( MeterWidth, MeterHeight ).Create();

		// The finished picture is black where there is little light, so the shader shows the light itself: doublings, from -12 to 4
		Scene.RenderAttributes.Set( "DsrMeter", 1f );
		Scene.Camera.RenderToTexture( meter, default );
		Scene.RenderAttributes.Set( "DsrMeter", 0f );
		meter.GetPixelsAsync( pixels =>
		{
			// The average of the logarithm, so that small bright things do not count for much
			float total = 0, baked = 0;
			var walls = 0;
			foreach ( var pixel in pixels )
			{
				total += pixel.g / 255f * 16 - 12;
				if ( pixel.r == 0 ) continue;
				baked += pixel.r / 255f;
				walls++;
			}

			if ( pixels.Length > 0 ) measured = MathF.Pow( 2, total / pixels.Length );
			if ( walls > pixels.Length * FewestWalls ) measuredWallLight = MathF.Pow( baked / walls, 2 ) * BakedStrength;
		} );
	}

	static Texture Load( Capture capture, (string Kind, int Level) cube ) => Texture.Load( $"{capture.Folder}/{CubeName( capture.Place, cube )}.vtex" );

	void Apply( RenderAttributes attributes )
	{
		for ( var i = 0; i < CubeMaps.Length; i++ )
		{
			attributes.Set( Attributes[i], fromCubes[i] );
			attributes.Set( $"{Attributes[i]}Next", toCubes[i] );
		}

		attributes.Set( "DsrCubeBlend", blend );
		attributes.Set( "DsrTone", new Vector4( CurrentExposure, adapted, view.Saturation, 0 ) );
		attributes.Set( "DsrWallLight", wallLight );
		attributes.Set( "DsrContrast", view.Contrast );
		attributes.Set( "DsrBrightness", view.Brightness );
		attributes.Set( "DsrShadow", new Vector4( view.ShadowStrength, view.ShadowFade.x, 1 / MathF.Max( 1, view.ShadowFade.y ), DistantShadow * view.ShadowStrength ) );
		Surface.Apply( attributes );
		attributes.Set( "DsrLit", 1f );
	}
}

/// <summary>The light settings of one part of a map.</summary>
[Hide]
public sealed class PartLighting : Component, Component.ExecuteInEditor
{
	/// <summary>Objects have no baked light, which the shader makes brighter. Without the same they would be black next to the walls.</summary>
	const float Lift = 1.7f, ObjectShadow = 0.75f;

	[Property] public SurfaceLight Light { get; set; }
	[Property] public bool IsObject { get; set; }

	protected override void OnEnabled()
	{
		if ( GetComponent<ModelRenderer>() is not { } renderer ) return;
		Light.Apply( renderer.Attributes );
		if ( !IsObject ) return;
		renderer.Attributes.Set( "DsrUnbaked", Lift );
		renderer.Attributes.Set( "DsrShadowStrength", ObjectShadow );
		if ( GetComponent<Prop>() is { } prop ) prop.OnGibsCreated = LightPieces;
	}

	/// <summary>What is left of it lies in the same light.</summary>
	void LightPieces( List<Gib> pieces )
	{
		foreach ( var piece in pieces )
		{
			var lighting = piece.AddComponent<PartLighting>( false );
			(lighting.Light, lighting.IsObject) = (Light, true);
			lighting.Enabled = true;
		}
	}
}

/// <summary>Lights a character and all it wears by the place it stands on. It can be added to any.</summary>
[Hide]
public sealed class CharacterLighting : Component
{
	/// <summary>Armor in full shadow would be black, as metal has no color but that of what it reflects.</summary>
	const float ShadowStrength = 0.75f;

	const float Interval = 0.2f, FadeTime = 0.7f;

	SurfaceLight current, from, wanted;
	float blend = 1;
	bool hasLight;
	TimeUntil nextLook = Random.Shared.Float( 0, Interval );

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless ) return;
		var looks = nextLook <= 0 || !hasLight;
		if ( looks )
		{
			nextLook = Interval;
			var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up * 20, WorldPosition + Vector3.Down * 200 ).WithTag( "world" ).Run().GameObject?.GetComponent<MapGround>();
			if ( ground is { IsLit: true } && !(hasLight && ground.Light.Equals( wanted )) )
			{
				(from, wanted, blend) = (current, ground.Light, hasLight ? 0 : 1);
				hasLight = true;
			}
		}

		if ( !hasLight || !looks && blend >= 1 ) return;
		blend = MathF.Min( 1, blend + Time.Delta / FadeTime );
		current = from.Towards( wanted, blend );

		// What it wears and holds can change at any time
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() )
		{
			current.Apply( renderer.Attributes );
			renderer.Attributes.Set( "DsrShadowStrength", ShadowStrength );
		}
	}
}

/// <summary>
/// A lamp of the map. The shader makes the engine's lights as bright on screen in the dark as in the sun, but this one
/// belongs to the map and gets brighter and darker with it.
/// </summary>
[Hide]
public sealed class MapLamp : Component
{
	/// <summary>The shader makes all lights this much stronger, so that those of others look as they were meant to.</summary>
	const float ShaderStrength = 16;

	[Property] public Vector3 Color { get; set; }

	MapLighting lighting;

	protected override void OnUpdate()
	{
		if ( !lighting.IsValid() ) lighting = Scene.Get<MapLighting>();
		if ( !lighting.IsValid() || GetComponent<PointLight>() is not { } light ) return;
		var color = Color * lighting.CurrentExposure / ShaderStrength;
		light.LightColor = new Color( color.x, color.y, color.z );
	}
}

/// <summary>Captures reflections again once the map has had time to appear, as the first capture sees nothing.</summary>
[Hide]
public sealed class LateReflections : Component
{
	TimeSince timeSinceStart;

	protected override void OnStart() => timeSinceStart = 0;

	protected override void OnUpdate()
	{
		if ( timeSinceStart < 1 ) return;

		// The probe captures whenever it is enabled
		var probe = GetComponent<EnvmapProbe>();
		probe.Enabled = false;
		probe.Enabled = true;
		Enabled = false;
	}
}
