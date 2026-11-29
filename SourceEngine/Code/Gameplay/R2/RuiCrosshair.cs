using System;
using Sandbox.Npcs;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's weapon crosshairs drawn as the game draws them. A script's RUI_CrosshairData names a RUI asset
/// (ui/crosshair_*, in the ui RPaks): quads on a 1920x1080 canvas, centred on the screen and scaled by its height, each white
/// or a HUD atlas image (rui/hud/crosshairs/*), placed, aligned and rotated (in turns, clockwise, about a pivot) by the asset's
/// transforms, coloured by its styles, at positions and sizes its compiled function in r2/paks/Win64/ui(NN).dll computes from
/// the arguments the script binds. White quads are outlined by a larger black one drawn first; images carry their own outline.
/// <para>
/// The arguments, as client.dll fills them: adjustedSpread is tan(spread + base_spread) / tan(min(fov, 90) / 2), the cone's edge
/// in half-heights of the screen with fov the player's 4:3 horizontal one; every crosshair's alpha is 0.75 - adsFrac, less 0.55
/// while sprinting or reloading; teamColor is white, the ally colour on a teammate, the enemy colour on an enemy within the
/// script's red_crosshair_range. RUI works in linear colour: its constants are converted to sRGB to paint.
/// </para>
/// </summary>
internal static class RuiCrosshair
{
	/// <param name="Locked">The smart pistol has a full lock on a target.</param>
	public readonly record struct Args( float Spread, float Aim, bool Sprinting, bool Reloading, bool Firing, Color Team, bool Locked = false );

	/// <summary>The default (0.98 grey) and the normal colour-vision ally and enemy colours client.dll gives teamColor.</summary>
	public static readonly Color Neutral = Color.FromBytes( 250, 250, 250 ), Ally = Color.FromBytes( 87, 151, 219 ), Enemy = Color.FromBytes( 225, 10, 10 );

	/// <summary>The smart pistol's smart-core colour, a linear RUI constant.</summary>
	static readonly Color SmartCore = Srgb( 0.39f, 0.78f, 1 );

	static readonly Dictionary<string, Texture> Images = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The crosshair's tan(spread + base_spread) / tan(min(fov, 90) / 2): the game's fov is the 4:3 horizontal one, which a
	/// wider screen keeps vertically, so the edge lands at three quarters of the cone's true edge on screen.
	/// </summary>
	public static float AdjustedSpread( float degrees, CameraComponent camera )
	{
		var tangent = MathF.Tan( (camera.FieldOfView * 0.5f).DegreeToRadian() );
		var vertical = camera.FovAxis == CameraComponent.Axis.Horizontal ? tangent * Screen.Height / Screen.Width : tangent;
		return MathF.Tan( degrees.DegreeToRadian() ) / Math.Min( vertical * 4 / 3, 1 );
	}

	/// <summary>The teamColor client.dll picks from what the view's centre is on.</summary>
	public static Color TeamColor( Scene scene, Ray view, GameObject owner, float enemyRange )
	{
		var tr = scene.Trace.Ray( view, 32768 ).IgnoreGameObjectHierarchy( owner ).WithoutTags( "trigger", "ragdoll" ).Run();
		if ( !tr.Hit || tr.GameObject?.Components.GetInAncestorsOrSelf<BaseNpc>() is not { } npc || npc.Health <= 0 )
			return Neutral;
		return npc.GetDisposition( owner ) switch
		{
			Disposition.Friendly => Ally,
			Disposition.Hostile or Disposition.Fearful when tr.Distance < enemyRange => Enemy,
			_ => Neutral,
		};
	}

	public static void Draw( Painter painter, Vector2 center, string ui, in Args a )
	{
		var scale = Screen.Height / 1080f;
		var c = new Canvas( center - new Vector2( 960, 540 ) * scale, scale );
		var alpha = 0.75f - a.Aim - (a.Sprinting || a.Reloading ? 0.55f : 0);
		var color = a.Team.WithAlpha( alpha );
		var black = Color.Black.WithAlpha( alpha );
		// adjustedSpread * 540: the cone's edge in canvas pixels from the centre.
		var s = a.Spread * 540;
		switch ( ui?.Replace( "ui/crosshair_", "" ) )
		{
			case "tri":
			{
				// A top bar and two bars angled 27 degrees down from the sides, which open diagonally; the dot hides while firing.
				var dot = a.Firing ? Color.Transparent : color;
				var dotOutline = a.Firing ? Color.Transparent : black;
				c.Quad( painter, new( 960, 542 ), new( 0.5f, 1 ), new( 8, 8 ), dotOutline );
				c.Quad( painter, new( 960, 540 ), new( 0.5f, 1 ), new( 4, 4 ), dot );
				c.Quad( painter, new( 960, 522 - s ), new( 0.5f, 1 ), new( 8, 24 ), black );
				c.Quad( painter, new( 960, 520 - s ), new( 0.5f, 1 ), new( 4, 20 ), color );
				var side = 0.66f * s;
				c.Quad( painter, new( 924 - side, 547 + side ), new( 1, 0.5f ), new( 24, 8 ), black, -0.075f, new( 1, 0.5f ) );
				c.Quad( painter, new( 922 - side, 548 + side ), new( 1, 0.5f ), new( 20, 4 ), color, -0.075f, new( 1, 0.5f ) );
				c.Quad( painter, new( 996 + side, 547 + side ), new( 0, 0.5f ), new( 24, 8 ), black, 0.075f, new( 0, 0.5f ) );
				c.Quad( painter, new( 998 + side, 548 + side ), new( 0, 0.5f ), new( 20, 4 ), color, 0.075f, new( 0, 0.5f ) );
				break;
			}
			case "plus":
				// Four bars, 20 by 4 with a 2 pixel outline, 8 pixels clear of the centre and pushed out by the spread.
				c.Box( painter, new( 956, 508 - s ), new( 964, 532 - s ), black );
				c.Box( painter, new( 958, 510 - s ), new( 962, 530 - s ), color );
				c.Box( painter, new( 956, 548 + s ), new( 964, 572 + s ), black );
				c.Box( painter, new( 958, 550 + s ), new( 962, 570 + s ), color );
				c.Box( painter, new( 928 - s, 536 ), new( 952 - s, 544 ), black );
				c.Box( painter, new( 930 - s, 538 ), new( 950 - s, 542 ), color );
				c.Box( painter, new( 968 + s, 536 ), new( 992 + s, 544 ), black );
				c.Box( painter, new( 970 + s, 538 ), new( 990 + s, 542 ), color );
				break;
			case "alternator":
				// A corner bracket either side turned into < >, and a dot.
				c.Quad( painter, new( 960 - s, 540 ), new( 0.5f ), new( 24, 24 ), color, 0.125f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960 + s, 540 ), new( 0.5f ), new( 24, 24 ), color, 0.625f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 8, 8 ), color, image: "rui/hud/crosshairs/crosshair_dot" );
				break;
			case "shotgun":
				Arcs( painter, c, s, 32, color );
				break;
			case "lstar":
				Arcs( painter, c, s, 20, color );
				break;
			case "wingman":
				Arcs( painter, c, s, 32, color );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 8, 8 ), color, image: "rui/hud/crosshairs/crosshair_dot" );
				break;
			case "wingman_n":
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 6, 6 ), black );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 3, 3 ), color );
				break;
			case "mozambique":
				// Its three pellets: a dot at the centre and two below either side, whatever the spread.
				foreach ( var at in (ReadOnlySpan<Vector2>)[new( 960, 540 ), new( 938, 554 ), new( 982, 554 )] )
				{
					c.Quad( painter, at, new( 0.5f ), new( 8, 8 ), black );
					c.Quad( painter, at, new( 0.5f ), new( 4, 4 ), color );
				}
				break;
			case "mastiff":
				// Its horizontal fan, whatever the spread.
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 256, 128 ), color, image: "rui/hud/crosshairs/crosshair_cross_sides" );
				break;
			case "smart_pistol":
			{
				// The smart-core search box, always at full alpha; the lock bars beside it only show with a lock (not implemented).
				const string corner = "rui/hud/crosshairs/smart_ammo_corner";
				// Red once a target is locked, as the lock rings and lines turn.
				var core = a.Locked ? Enemy : SmartCore;
				c.Quad( painter, new( 780, 370 ), new( 0.5f ), new( 160, 160 ), core, image: corner );
				c.Quad( painter, new( 1140, 370 ), new( 0.5f ), new( 160, 160 ), core, image: corner, mirror: new( -1, 1 ) );
				c.Quad( painter, new( 780, 710 ), new( 0.5f ), new( 160, 160 ), core, image: corner, mirror: new( 1, -1 ) );
				c.Quad( painter, new( 1140, 710 ), new( 0.5f ), new( 160, 160 ), core, 0.5f, image: corner );
				c.Quad( painter, new( 730, 540 ), new( 0.5f ), new( 16, 256 ), core, 0.5f, image: "rui/hud/smart_core/smart_ammo_measure" );
				c.Quad( painter, new( 1190, 540 ), new( 0.5f ), new( 16, 256 ), core, image: "rui/hud/smart_core/smart_ammo_measure" );
				break;
			}
			// crosshair_sniper_amped (Kraber, Longbow, Double Take) shows its corners only while the weapon is amped: none here.
		}
	}

	/// <summary>Four quarter-ring arcs that sit on the spread's diagonals, closing into a ring at small spreads.</summary>
	static void Arcs( Painter painter, in Canvas c, float s, float size, Color color )
	{
		const string arc = "rui/hud/crosshairs/crosshair_arc";
		c.Quad( painter, new( 960 - s, 540 + s ), new( 0.5f ), new( size, size ), color, image: arc );
		c.Quad( painter, new( 960 + s, 540 - s ), new( 0.5f ), new( size, size ), color, 0.5f, image: arc );
		c.Quad( painter, new( 960 - s, 540 - s ), new( 0.5f ), new( size, size ), color, 0.25f, image: arc );
		c.Quad( painter, new( 960 + s, 540 + s ), new( 0.5f ), new( size, size ), color, 0.75f, image: arc );
	}

	readonly record struct Canvas( Vector2 Origin, float Scale )
	{
		/// <summary>A quad at a canvas point, aligned on it, turned about its pivot (a fraction of its size), white or an image.</summary>
		public void Quad( Painter painter, Vector2 at, Vector2 align, Vector2 size, Color color, float turns = 0, Vector2? pivot = null,
			string image = null, Vector2? mirror = null )
		{
			if ( color.a <= 0.003f ) return;
			Texture texture = null;
			if ( image is not null && (texture = Image( image )) is null ) return;
			var pixels = size * Scale;
			var p = pivot ?? new Vector2( 0.5f );
			using var scope = painter.Scope();
			painter.Translate( Origin + at * Scale - align * pixels + p * pixels );
			if ( turns != 0 ) painter.Rotate( turns * 360 );
			if ( mirror is { } m ) painter.Scale( m );
			var rect = new Rect( -p * pixels, pixels );
			if ( texture is not null )
			{
				painter.Texture( texture, rect, color );
				return;
			}
			painter.Stroke = Stroke.None;
			painter.Fill = Fill.Solid( color );
			painter.Rect( rect );
		}

		/// <summary>A white quad between two canvas corners.</summary>
		public void Box( Painter painter, Vector2 min, Vector2 max, Color color ) =>
			Quad( painter, min, Vector2.Zero, max - min, color, pivot: Vector2.Zero );
	}

	/// <summary>A HUD image from the ui RPaks' atlases, read back once (the first costs loading the atlas); null when missing.</summary>
	static Texture Image( string name )
	{
		if ( Images.TryGetValue( name, out var texture ) ) return texture;
		texture = (Sandbox.Mounting.Directory.Get( "r2" ) as Mount)?.Assets?.LoadUiImage( name );
		return Images[name] = texture;
	}

	static Color Srgb( float r, float g, float b )
	{
		static float Encode( float x ) => x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow( x, 1 / 2.4f ) - 0.055f;
		return new Color( Encode( r ), Encode( g ), Encode( b ) );
	}
}
