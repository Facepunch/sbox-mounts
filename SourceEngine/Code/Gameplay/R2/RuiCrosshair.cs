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
	/// <param name="Charge">The Charge Rifle / Cold War charge fraction, 0 to 1.</param>
	/// <param name="ArcherLocked">The Archer has finished locking its target.</param>
	/// <param name="ArcherLock">The Archer's lock-on progress, 0 to 1.</param>
	/// <param name="Amped">The effective weapon script has a burn mod.</param>
	public readonly record struct Args( float Spread, float Aim, bool Sprinting, bool Reloading, bool Firing, Color Team, bool Locked = false,
		float Charge = 0f, bool ArcherLocked = false, float ArcherLock = 0f, bool Amped = false );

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
		var clamped = float.IsFinite( degrees ) ? Math.Clamp( degrees, 0f, 89f ) : 0f;
		var spreadTan = MathF.Tan( clamped.DegreeToRadian() );
		if ( !camera.IsValid() ) return spreadTan;
		var tangent = MathF.Tan( (camera.FieldOfView * 0.5f).DegreeToRadian() );
		var screenHeight = MathF.Max( 1f, Screen.Height );
		var screenWidth = MathF.Max( 1f, Screen.Width );
		var vertical = camera.FovAxis == CameraComponent.Axis.Horizontal ? tangent * screenHeight / screenWidth : tangent;
		return spreadTan / MathF.Max( 0.01f, MathF.Min( vertical * 4f / 3f, 1f ) );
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
		var scale = Math.Clamp( Screen.Height / 1080f, 0.5f, 2.5f );
		var c = new Canvas( center - new Vector2( 960, 540 ) * scale, scale );
		var alpha = Math.Clamp( 0.75f - a.Aim - (a.Sprinting || a.Reloading ? 0.55f : 0f), 0f, 1f );
		var color = a.Team.WithAlpha( alpha );
		var black = Color.Black.WithAlpha( alpha );
		// adjustedSpread * 540: the cone's edge in canvas pixels from the centre.
		var spread = float.IsFinite( a.Spread ) ? a.Spread : 0f;
		var s = Math.Clamp( spread * 540f, 0f, 420f );
		var key = ui?.Replace( "ui/crosshair_", "", StringComparison.OrdinalIgnoreCase ).ToLowerInvariant();
		switch ( key )
		{
			case "tri":
				DrawTri( painter, c, s, a, color, black );
				break;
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
			case "circle2":
			{
				// Retail EPG crosshair: single crosshair_circle image scaled by the pixel spread cone diameter.
				var diameter = MathF.Max( 48f, s * 2f );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( diameter, diameter ), color, image: "rui/hud/crosshairs/crosshair_circle" );
				break;
			}
			case "charge_rifle":
			{
				// Retail crosshair_charge_rifle (ui(11).dll 0x1ad70): 5x5/4x4 centre dot + fixed 100x100 (50px radius) symmetric
				// left/right curved charge arcs spanning 0.3 turns each (0.4->0.1 and 0.6->0.9) that brighten while charging.
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 5, 5 ), black );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 4, 4 ), color );
				var charge = Math.Clamp( a.Charge, 0f, 1f );
				var ringRadius = 46f * scale;
				var trackAlpha = Math.Clamp( charge > 0.01f ? 0.5f : alpha * 0.45f, 0f, 1f );
				if ( trackAlpha > 0.003f )
				{
					// Left and right C-shaped charge bracket tracks (±54° around 9 o'clock and 3 o'clock).
					const float HalfSpan = 0.15f * MathF.Tau;
					var trackColor = Color.Black.WithAlpha( trackAlpha );
					DrawArc( painter, center, ringRadius, 6.5f * scale, trackColor, -HalfSpan, HalfSpan );
					DrawArc( painter, center, ringRadius, 6.5f * scale, trackColor, MathF.PI - HalfSpan, MathF.PI + HalfSpan );
					var outlineColor = a.Team.WithAlpha( trackAlpha * 0.45f );
					DrawArc( painter, center, ringRadius, 2.2f * scale, outlineColor, -HalfSpan, HalfSpan );
					DrawArc( painter, center, ringRadius, 2.2f * scale, outlineColor, MathF.PI - HalfSpan, MathF.PI + HalfSpan );
					if ( charge > 0.01f )
					{
						var span = HalfSpan * charge;
						var hot = Color.Lerp( a.Team, new Color( 0.965f, 0.525f, 0.157f ), Math.Clamp( charge * 1.25f, 0f, 1f ) );
						if ( charge >= 0.85f ) hot = Color.Lerp( hot, Enemy, (charge - 0.85f) / 0.15f );
						var fillColor = hot.WithAlpha( Math.Clamp( 0.65f + 0.35f * charge, 0f, 1f ) );
						DrawArc( painter, center, ringRadius, 4.2f * scale, fillColor, -span, span );
						DrawArc( painter, center, ringRadius, 4.2f * scale, fillColor, MathF.PI - span, MathF.PI + span );
					}
				}
				break;
			}
			case "smr":
			{
				// Retail SMR crosshair: three 120-degree symmetric triangles orbiting the spread cone.
				var radius = MathF.Max( 26f, s * 0.55f + 20f );
				for ( var i = 0; i < 3; i++ )
				{
					var turns = i / 3f;
					var angle = (turns - 0.25f) * MathF.Tau;
					var at = new Vector2( 960f + MathF.Cos( angle ) * radius, 540f + MathF.Sin( angle ) * radius );
					c.Quad( painter, at, new( 0.5f ), new( 28, 28 ), black, turns + 0.5f, image: "rui/hud/crosshairs/crosshair_triangle_shadow" );
					c.Quad( painter, at, new( 0.5f ), new( 28, 28 ), color, turns + 0.5f, image: "rui/hud/crosshairs/crosshair_triangle" );
				}
				break;
			}
			case "grenade_launcher":
			case "grenade_launcher2":
			{
				// Retail MGL & Softball crosshairs: crosshair_grenade_launcher side brackets + crosshair_cardinal rangefinder.
				var spreadX = MathF.Max( s, 14f );
				var cardinalY = key == "grenade_launcher2" ? 582f : 550f;
				c.Quad( painter, new( 960 - spreadX, 540 ), new( 0.5f ), new( 64, 64 ), color, image: "rui/hud/crosshairs/crosshair_grenade_launcher" );
				c.Quad( painter, new( 960 + spreadX, 540 ), new( 0.5f ), new( 64, 64 ), color, image: "rui/hud/crosshairs/crosshair_grenade_launcher", mirror: new( -1, 1 ) );
				c.Quad( painter, new( 960, cardinalY ), new( 0.5f ), new( 64, 64 ), color, image: "rui/hud/crosshairs/crosshair_cardinal" );
				break;
			}
			case "sniper_amped":
				if ( !a.Amped ) break;
				const string cornerImage = "rui/hud/crosshairs/crosshair_corner";
				var gap = 24f + s;
				c.Quad( painter, new( 960 - gap, 540 ), new( 0.5f ), new( 24 ), color, 0.125f, image: cornerImage );
				c.Quad( painter, new( 960 + gap, 540 ), new( 0.5f ), new( 24 ), color, 0.625f, image: cornerImage );
				break;
			default:
				// Unknown or new RUI names keep a usable crosshair instead of drawing nothing.
				DrawTri( painter, c, s, a, color, black );
				break;
		}
		if ( a.ArcherLocked || a.ArcherLock > 0.01f ) DrawArcherLock( painter, c, a );
	}

	static void DrawTri( Painter painter, in Canvas c, float s, in Args a, Color color, Color black )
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
	}

	/// <summary>The Archer's targeting box and lock progress, kept visible while aiming.</summary>
	static void DrawArcherLock( Painter painter, in Canvas c, in Args a )
	{
		var lockAlpha = a.ArcherLocked ? 0.95f : Math.Clamp( 0.65f + 0.3f * a.Aim, 0f, 1f );
		var lockColor = (a.ArcherLocked ? Enemy : SmartCore).WithAlpha( lockAlpha );
		var dark = Color.Black.WithAlpha( lockAlpha );
		const float Half = 64f, Corner = 18f, Thick = 4f;
		var min = new Vector2( 960 - Half, 540 - Half );
		var max = new Vector2( 960 + Half, 540 + Half );
		static void Segment( Painter p, in Canvas canvas, Vector2 from, Vector2 to, Color color )
		{
			var lo = new Vector2( MathF.Min( from.x, to.x ), MathF.Min( from.y, to.y ) );
			var hi = new Vector2( MathF.Max( from.x, to.x ), MathF.Max( from.y, to.y ) );
			canvas.Box( p, lo, hi, color );
		}
		ReadOnlySpan<(Vector2 Corner, float Dx, float Dy)> corners =
		[
			(min, 1f, 1f),
			(new( max.x, min.y ), -1f, 1f),
			(max, -1f, -1f),
			(new( min.x, max.y ), 1f, -1f)
		];
		foreach ( var (corner, dx, dy) in corners )
		{
			var outset = new Vector2( 1.5f * dx, 1.5f * dy );
			var horizontal = corner + new Vector2( dx * Corner, dy * Thick );
			var vertical = corner + new Vector2( dx * Thick, dy * Corner );
			Segment( painter, c, corner - outset, horizontal + outset, dark );
			Segment( painter, c, corner - outset, vertical + outset, dark );
			Segment( painter, c, corner, horizontal, lockColor );
			Segment( painter, c, corner, vertical, lockColor );
		}
		const float BarWidth = 120f, BarHeight = 6f;
		var barMin = new Vector2( 960 - BarWidth * 0.5f, 540 + Half + 12f );
		var progress = a.ArcherLocked ? 1f : Math.Clamp( a.ArcherLock, 0f, 1f );
		c.Box( painter, barMin - new Vector2( 2f ), barMin + new Vector2( BarWidth + 2f, BarHeight + 2f ), dark );
		if ( progress > 0.001f ) c.Box( painter, barMin, barMin + new Vector2( BarWidth * progress, BarHeight ), lockColor );
	}

	/// <summary>Draws a circular arc between two angles in radians (0 = 3 o'clock, increasing clockwise).</summary>
	static void DrawArc( Painter painter, Vector2 center, float radius, float thickness, Color color, float startRadians, float endRadians )
	{
		var sweep = endRadians - startRadians;
		if ( color.a <= 0.003f || MathF.Abs( sweep ) <= 0.001f || radius <= 0.5f ) return;
		var steps = Math.Max( 4, (int)MathF.Ceiling( MathF.Abs( sweep ) / MathF.Tau * 48f ) );
		using var scope = painter.Scope();
		painter.Fill = Fill.None;
		painter.Stroke = Stroke.Solid( color, thickness );
		var previous = center + new Vector2( MathF.Cos( startRadians ), MathF.Sin( startRadians ) ) * radius;
		for ( var i = 1; i <= steps; i++ )
		{
			var angle = startRadians + sweep * (i / (float)steps);
			var next = center + new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) ) * radius;
			painter.Line( previous, next );
			previous = next;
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
