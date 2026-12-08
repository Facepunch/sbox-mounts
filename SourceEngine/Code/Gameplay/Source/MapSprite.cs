using System;

namespace Source1;

public sealed class MapSprite : Component, IMapInput
{
	[Property] public string Mount { get; set; }
	[Property] public string MaterialPath { get; set; }
	[Property] public string ContentRoot { get; set; }
	[Property] public int RenderMode { get; set; }
	[Property] public bool NoDissipation { get; set; }
	[Property] public bool StartOn { get; set; }
	[Property] public float Scale { get; set; } = 1;
	[Property] public Color Tint { get; set; } = Color.White;

	SpriteRenderer renderer;
	Vector2 size;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( Mount ) is not SourceGameMount mount ) return;
		try
		{
			var material = mount.GetSourceMaterial( MaterialPath );
			if ( string.IsNullOrWhiteSpace( material.BaseTexturePath ) ) return;
			var source = mount.GetSourceTexture( material.BaseTexturePath, ContentRoot );
			var texture = material.SamplesLinear ? source.GetLinearSprite() : source.GetFrame( 0 );
			if ( texture is null || texture.IsError ) return;
			renderer = GameObject.AddComponent<SpriteRenderer>();
			renderer.Sprite = material.GetSprite( texture );
			renderer.Additive = RenderMode is 3 or 5 or 9;
			renderer.Lighting = false;
			renderer.Shadows = false;
			renderer.IsSorted = true;
			renderer.AlphaCutoff = 0;
			size = new Vector2( texture.Width, texture.Height ) * (Scale == 0 ? 1 : Scale);
			renderer.Size = size;
			renderer.Color = Tint;
			renderer.Enabled = StartOn;
		}
		catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"Map sprite '{MaterialPath}' could not load: {e.Message}" );
		}
	}

	protected override void OnUpdate()
	{
		if ( !renderer.IsValid() || !renderer.Enabled || NoDissipation || RenderMode is not (3 or 9) || Scene.Camera is not { } camera ) return;
		var distance = MathF.Max( 1, camera.WorldPosition.Distance( WorldPosition ) );
		var radius = RenderMode == 9 ? 2400f : 1200f;
		renderer.Color = (Tint * MathF.Min( 1, radius * radius / (distance * distance) )).WithAlpha( Tint.a );
		if ( RenderMode == 3 ) renderer.Size = size * (distance / 200);
	}

	public void TurnOn() { StartOn = true; if ( renderer.IsValid() ) renderer.Enabled = true; }
	public void TurnOff() { StartOn = false; if ( renderer.IsValid() ) renderer.Enabled = false; }
	public void Toggle() { if ( StartOn ) TurnOff(); else TurnOn(); }

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"showsprite" or "turnon" => this.Call( nameof( TurnOn ) ),
		"hidesprite" or "turnoff" => this.Call( nameof( TurnOff ) ),
		"toggle" => this.Call( nameof( Toggle ) ),
		_ => null
	};
}
