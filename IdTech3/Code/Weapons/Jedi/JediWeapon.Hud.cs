namespace IdTech3.jedi;

public abstract partial class JediWeapon
{
	[Property, Range( 0, 9 ), Group( "Jedi Academy HUD" )]
	public int CrosshairIndex { get; set; } = 1;
	[Property, Range( 8, 64 ), Group( "Jedi Academy HUD" )]
	public float CrosshairSize { get; set; } = 24;

	[Property, Group( "Jedi Academy HUD" )]
	public bool DynamicCrosshair { get; set; } = true;
	[Property, Group( "Jedi Academy HUD" )]
	public Vector2 CrosshairOffset
	{
		get; set;
	}

	public Texture CrosshairTexture => CrosshairIndex == 0 ? null : (Sandbox.Mounting.Directory.Get( "jediacademy" ) as JediAcademyMount)?.LoadTexture( $"gfx/2d/crosshair{(char)('a' + Math.Clamp( CrosshairIndex, 1, 9 ) % 9)}.tga" );

	public Rect GetCrosshairRect( Vector2 center, float height )
	{
		float size = CrosshairSize * height / 480f * (Motion?.PickupScale ?? 1);
		if ( !DynamicCrosshair )
			center += CrosshairOffset * (height / 480f);
		return new Rect( center.x - size * .5f, center.y - size * .5f, size, size );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( zoomed || CrosshairIndex == 0 || CrosshairTexture is not { } texture )
			return;
		using var scope = painter.Scope();
		var hit = TraceCrosshair( AimRay, DynamicCrosshair );
		if ( DynamicCrosshair && Scene.Camera.IsValid() )
		{
			var projected = Scene.Camera.PointToScreenNormal( hit.EndPosition, out bool behind );
			if ( behind )
				return;
			center = painter.Bounds.Position + projected * painter.Bounds.Size;
		}
		var target = hit.GameObject?.GetComponentInParent<IDamageable>();
		var color = target == null ? Color.White : hit.GameObject.GetComponentInParent<PlayerController>() != null ? Color.Red : Color.Yellow;
		painter.BlendMode = BlendMode.Normal;
		painter.Texture( texture, GetCrosshairRect( center, painter.Bounds.Height ), color );
	}

	public override void DrawHud( Painter painter, Vector2 center )
	{
		base.DrawHud( painter, center );
		if ( !zoomed && this is JediSaberWeapon saber )
			DrawSaberStatus( painter, saber );
		if ( !zoomed || Sandbox.Mounting.Directory.Get( "jediacademy" ) is not JediAcademyMount mount )
			return;
		using var scope = painter.Scope();
		float scale = painter.Bounds.Height / 480f;
		var maskRect = new Rect( center.x - 320 * scale, center.y - 240 * scale, 640 * scale, 480 * scale );
		painter.Fill = Color.Black;
		if ( maskRect.Left > painter.Bounds.Left )
			painter.Rect( new Rect( painter.Bounds.Left, painter.Bounds.Top, maskRect.Left - painter.Bounds.Left, painter.Bounds.Height ) );
		if ( maskRect.Right < painter.Bounds.Right )
			painter.Rect( new Rect( maskRect.Right, painter.Bounds.Top, painter.Bounds.Right - maskRect.Right, painter.Bounds.Height ) );
		var mask = mount.LoadTexture( "gfx/2d/cropcircle2.tga" );
		if ( mask != null )
			painter.Texture( mask, maskRect, Color.White );
		if ( mount.LoadTexture( "gfx/2d/cropcircle.tga" ) is { } insert )
		{
			using var insertScope = painter.Scope();
			painter.Translate( center );
			painter.Rotate( -.92f * 180f / MathF.PI );
			painter.Texture( insert, new Rect( -320 * scale, -240 * scale, 640 * scale, 480 * scale ), Color.White );
		}
		// The original zoom charge strip uses this art independently of the targeting mask.
		if ( charging && mount.LoadTexture( "gfx/2d/crop_charge.tga" ) is { } charge )
		{
			float progress = Math.Clamp( chargeAge / 1.5f, 0, 1 );
			var strip = new Rect( maskRect.Left + 257 * scale, maskRect.Top + 435 * scale, 134 * scale, 34 * scale );
			painter.Clip( new Rect( strip.Left, strip.Top, strip.Width * progress, strip.Height ) );
			painter.Texture( charge, strip, Color.White );
		}
	}

	private void DrawSaberStatus( Painter painter, JediSaberWeapon saber )
	{
		if ( !IsActive || Owner is not { IsValid: true } owner )
			return;

		using var scope = painter.Scope();
		var bounds = painter.Bounds;
		float scale = Math.Clamp( bounds.Height / 900f, .65f, 1.65f );
		float bottom = bounds.Bottom - 118 * scale;
		var health = owner.GameObject.GetComponent<IDamageable>();
		if ( health is { MaxHealth: > 0 } )
		{
			var left = new Vector2( bounds.Left + 22 * scale, bottom );
			DrawStatusCard( painter, left, scale, "HEALTH", MathF.Ceiling( health.Health ).ToString( "0" ),
				health.Health / health.MaxHealth, new Color( 1, .34f, .23f ) );
		}

		const float saberCardWidth = 234;
		var right = new Vector2( bounds.Right - (saberCardWidth + 22) * scale, bottom );
		var accent = JediSaberRules.Color( saber.BladeColor ).LerpTo( Color.White, .35f );
		DrawStatusCard( painter, right, scale, "FORCE", MathF.Ceiling( saber.ForceEnergy ).ToString( "0" ),
			saber.ForceEnergy / 100, accent, saberCardWidth );

		var (style, textureSuffix) = saber.Style switch
		{
			JediSaberStyle.Fast => ("Fast", "fast"),
			JediSaberStyle.Strong => ("Strong", "strong"),
			_ => ("Medium", "med")
		};
		if ( (Sandbox.Mounting.Directory.Get( "jediacademy" ) as JediAcademyMount)?.LoadTexture( $"gfx/hud/saber_styles{textureSuffix}" ) is { } icon )
			painter.Texture( icon, new Rect( right.x + 82 * scale, right.y + 9 * scale, 35 * scale, 31 * scale ), Color.White );

		painter.TextStyle = new TextStyle( "Roboto", 14 * scale, Color.White );
		painter.Text( style + " style", new Rect( right.x + 126 * scale, right.y + 6 * scale, 100 * scale, 18 * scale ) );
		painter.TextStyle = new TextStyle( "Roboto", 12 * scale, accent );
		string ability = saber.ForceJumping ? "Force Jump" : "Force Push [H]";
		painter.Text( ability, new Rect( right.x + 126 * scale, right.y + 26 * scale, 100 * scale, 17 * scale ) );
	}

	private static void DrawStatusCard( Painter painter, Vector2 origin, float scale, string label, string value, float fraction, Color accent, float width = 168 )
	{
		Rect Area( float x, float y, float width, float height ) =>
			new( origin.x + x * scale, origin.y + y * scale, width * scale, height * scale );

		painter.Fill = new Color( .05f, .075f, .105f, .9f );
		painter.Rect( Area( 0, 0, width, 60 ) );
		painter.Fill = accent;
		painter.Rect( Area( 0, 0, 3, 60 ) );
		painter.TextStyle = new TextStyle( "Roboto", 12 * scale, accent );
		painter.Text( label, Area( 12, 4, 82, 16 ) );
		painter.TextStyle = new TextStyle( "Roboto", 26 * scale, Color.White );
		painter.Text( value, Area( 12, 20, 82, 29 ) );

		float segment = (width - 24) / 8;
		int filled = (int)MathF.Ceiling( Math.Clamp( fraction, 0, 1 ) * 8 );
		for ( int i = 0; i < 8; i++ )
		{
			painter.Fill = i < filled ? accent : new Color( .21f, .25f, .29f, .9f );
			painter.Rect( Area( 12 + i * segment, 51, segment - 3, 3 ) );
		}
	}
}
