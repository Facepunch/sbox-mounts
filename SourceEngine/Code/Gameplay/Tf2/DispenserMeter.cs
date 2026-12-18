using System;

namespace Source1.Tf2;

/// <summary>
/// The metal gauge on the dispenser's two screens, laid out like TF2's scripts/screens/obj_dispenser_red.res: a
/// 480x240 background and a needle that turns from -85 degrees (empty) to 85 degrees (full) at 80 degrees a second.
/// The screens sit between the model's controlpanelN_ll and controlpanelN_ur attachments. Drawn on every client.
/// </summary>
internal sealed class DispenserMeter : IDisposable
{
	const float PanelWide = 480, PanelTall = 240;
	const float StartDegrees = -85, EndDegrees = 85, ApproachSpeed = 80;
	// The needle image's rectangle on the panel, and the point it turns about (rot_origin_x/y_percent).
	static readonly Rect Needle = new( 215, 40, 50, 200 );
	static readonly Vector2 Pivot = new( PanelWide * 0.5f, PanelTall * 0.90625f );

	readonly Dispenser _dispenser;
	readonly SceneCustomObject _object;
	readonly List<Vertex> _background = new(), _needle = new();
	Material _backgroundMaterial, _needleMaterial;
	bool? _blue;
	float _degrees = StartDegrees;

	public DispenserMeter( Dispenser dispenser )
	{
		_dispenser = dispenser;
		_object = new SceneCustomObject( dispenser.Scene.SceneWorld ) { RenderOverride = Draw };
		_object.Flags.IsOpaque = false;
		_object.Flags.IsTranslucent = true;
		_object.Flags.CastShadows = false;
	}

	/// <summary>Moves the needle towards the dispenser's metal and rebuilds the screens where the model puts them.</summary>
	public void Update( SkinnedModelRenderer renderer, bool visible, float fraction, bool blue )
	{
		_background.Clear();
		_needle.Clear();
		_object.RenderingEnabled = visible && renderer.IsValid() && renderer.Enabled;
		if ( !_object.RenderingEnabled ) return;

		if ( _blue != blue )
		{
			_blue = blue;
			_backgroundMaterial = Material.Load( $"mount://tf2/materials/vgui/dispenser_meter_bg_{(blue ? "blue" : "red")}.vmt.vmat" );
			_needleMaterial ??= Material.Load( "mount://tf2/materials/vgui/dispenser_meter_arrow.vmt.vmat" );
		}

		var target = StartDegrees + (EndDegrees - StartDegrees) * fraction.Clamp( 0, 1 );
		_degrees = _degrees.Approach( target, ApproachSpeed * Time.Delta );

		var bounds = BBox.FromPositionAndSize( renderer.WorldPosition, 1 );
		for ( var i = 0; i < 2; i++ )
		{
			if ( renderer.GetAttachment( $"controlpanel{i}_ll" ) is not { } ll || renderer.GetAttachment( $"controlpanel{i}_ur" ) is not { } ur ) continue;
			var screen = new Screen( ll, ur.Position, renderer.WorldPosition );
			screen.Add( _background, 0.4f, new Vector2( 0, 0 ), new Vector2( PanelWide, 0 ), new Vector2( PanelWide, PanelTall ), new Vector2( 0, PanelTall ) );
			screen.Add( _needle, 0.8f, Turn( Needle.TopLeft ), Turn( Needle.TopRight ), Turn( Needle.BottomRight ), Turn( Needle.BottomLeft ) );
			bounds = bounds.AddPoint( ll.Position ).AddPoint( ur.Position );
		}
		_object.Bounds = bounds.Grow( 4 );
	}

	/// <summary>A point of the needle image after turning it about the pivot. Panel space has y down, so positive is clockwise.</summary>
	Vector2 Turn( Vector2 point )
	{
		var radians = _degrees.DegreeToRadian();
		var (sin, cos) = MathF.SinCos( radians );
		var d = point - Pivot;
		return Pivot + new Vector2( d.x * cos - d.y * sin, d.x * sin + d.y * cos );
	}

	/// <summary>One screen: panel pixels mapped onto the model, from the lower left attachment's axes.</summary>
	readonly struct Screen
	{
		readonly Vector3 _origin, _right, _up, _normal;

		public Screen( Transform ll, Vector3 ur, Vector3 center )
		{
			var delta = ur - ll.Position;
			var forward = ll.Rotation.Forward;
			var left = ll.Rotation.Left;
			_right = forward * Vector3.Dot( delta, forward ) / PanelWide;
			_up = left * Vector3.Dot( delta, left ) / PanelTall;
			_origin = ll.Position;
			// Outward from the dispenser. Each layer sits a little further out so none of them flicker against each other or the model.
			var normal = _right.Cross( _up ).Normal;
			if ( Vector3.Dot( normal, ll.Position - center ) < 0 ) normal = -normal;
			_normal = normal;
		}

		Vertex At( Vector2 pixel, Vector2 uv, float lift ) => new()
		{
			Position = _origin + _normal * lift + _right * pixel.x + _up * (PanelTall - pixel.y),
			TexCoord0 = new Vector4( uv.x, uv.y, 0, 0 ),
			Color = Color.White,
			Normal = _normal
		};

		/// <summary>Adds a textured quad from its four corners in panel pixels (top left, top right, bottom right, bottom left), <paramref name="lift"/> inches out.</summary>
		public void Add( List<Vertex> list, float lift, Vector2 tl, Vector2 tr, Vector2 br, Vector2 bl )
		{
			var a = At( tl, new( 0, 0 ), lift );
			var b = At( tr, new( 1, 0 ), lift );
			var c = At( br, new( 1, 1 ), lift );
			var d = At( bl, new( 0, 1 ), lift );
			// One face, towards the outside. Drawing the back face too doubled the layer at the same depth.
			var facing = Vector3.Dot( (b.Position - a.Position).Cross( c.Position - a.Position ), _normal ) > 0;
			list.AddRange( facing ? [a, b, c, a, c, d] : [a, c, b, a, d, c] );
		}
	}

	void Draw( SceneObject obj )
	{
		if ( _backgroundMaterial.IsValid() && _background.Count > 0 ) Graphics.Draw( _background, _background.Count, _backgroundMaterial );
		if ( _needleMaterial.IsValid() && _needle.Count > 0 ) Graphics.Draw( _needle, _needle.Count, _needleMaterial );
	}

	public void Dispose() => _object?.Delete();
}
