using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>One layer of clouds: triangles around the eye, and how far its picture moves in a second.</summary>
sealed record CloudLayer( Vertex[] Corners, Pixels Picture, Vector2 Speed, bool Glows );

/// <summary>The clouds in front of a map's painted sky, which drift by like in the original.</summary>
[Hide]
public sealed class MapClouds : Component
{
	/// <summary>Further away than anything in a map, but not too far to be drawn.</summary>
	internal const float Distance = 60000;

	internal CloudLayer[] Layers { get; set; } = [];

	readonly List<(CloudLayer Layer, Texture Picture, Material Material, RenderAttributes Attributes)> _drawn = [];
	SceneCustomObject _drawing;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Layers.Length == 0 ) return;
		// Only the engine's own lines know the number of a way to read pictures
		var line = new SceneLineObject( Scene.SceneWorld ) { SamplerState = new() { Filter = Sandbox.Rendering.FilterMode.Trilinear, AddressModeU = Sandbox.Rendering.TextureAddressMode.Wrap, AddressModeV = Sandbox.Rendering.TextureAddressMode.Wrap } };
		int smooth = line.Attributes.GetInt( "SamplerIndex" );
		line.Delete();
		foreach ( var layer in Layers )
		{
			var picture = Texture.Create( layer.Picture.Width, layer.Picture.Height ).WithName( "waw_clouds" ).WithData<byte>( TextureDecoder.ToRgba( layer.Picture ) ).WithMips().Finish();
			var material = Material.Create( $"waw_clouds_{_drawn.Count}", "shaders/line.shader", false );
			material.Set( "g_tColor", picture );
			material.Set( "g_bFogEnabled", false );
			var attributes = new RenderAttributes();
			attributes.Set( "SamplerIndex", smooth );
			if ( layer.Glows ) attributes.SetCombo( "D_BLEND", 1 );
			_drawn.Add( (layer, picture, material, attributes) );
		}
		_drawing = new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = Draw, Flags = { IsTranslucent = true, IsOpaque = false, CastShadows = false } };
	}

	protected override void OnUpdate()
	{
		if ( _drawing is null || !Scene.Camera.IsValid() ) return;
		// The furthest thing of all has to be drawn first, and that goes by the middle of its box
		var eye = Scene.Camera.WorldPosition;
		_drawing.Bounds = new( eye - new Vector3( Distance ), eye + new Vector3( Distance, Distance, Distance * 3 ) );
	}

	void Draw( SceneObject self )
	{
		var eye = Graphics.CameraPosition;
		foreach ( var (layer, _, material, attributes) in _drawn )
		{
			// Whole pictures look the same, and small numbers are more exact
			float x = layer.Speed.x * Time.Now, y = layer.Speed.y * Time.Now;
			var moved = new Vector4( x - MathF.Floor( x ), y - MathF.Floor( y ), 0, 0 );
			var corners = new Vertex[layer.Corners.Length];
			for ( int i = 0; i < corners.Length; i++ )
			{
				corners[i] = layer.Corners[i];
				corners[i].Position += eye;
				corners[i].TexCoord0 += moved;
			}
			Graphics.Draw( corners.AsSpan(), corners.Length, material, attributes, Graphics.PrimitiveType.Triangles );
		}
	}

	protected override void OnDestroy()
	{
		_drawing?.Delete();
		_drawing = null;
		foreach ( var (_, picture, _, _) in _drawn ) picture.Dispose();
		_drawn.Clear();
	}
}
