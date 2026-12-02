namespace Source1.JabroniBrawl;

public sealed class ThrownRearGasGrenade : GasGrenadeCloud
{
	const float ScreenGlowDuration = 42;
	const string CloudParticle = "jb_grenade_fart_smoke";
	const string BurstParticle = "jb_grenade_fart_burst";
	static readonly Color ScreenGlowTint = Color.FromBytes( 131, 193, 81 );

	Texture _screenGlow;

	protected override float CloudDuration => 45;
	protected override Color TrailTint => new Color32( 140, 200, 40, 64 );
	protected override string BounceSound => "JB.Projectile.Grenade_Fart.Bounce";
	protected override string ExplosionSound => "JB.Projectile.Grenade_Fart.Explode";

	protected override void DamageCloud()
		=> Hl2.NpcBlast.RadiusDamage( Scene, WorldPosition + Vector3.Up, Radius, Damage,
			Attacker.IsValid() ? Attacker : GameObject, ["nervegas"], GameObject );

	protected override void PresentCloud()
	{
		if ( CloudEnd > CloudDuration - 2 ) MountedEffects.Attach( BurstParticle, GameObject, MountName );
		MountedEffects.Attach( CloudParticle, GameObject, MountName );
		_screenGlow = MountedEffects.SpriteTexture( "effects/jb/fart/fart_screen1", MountName );
	}

	protected override void UpdateCloudPresentation()
	{
		var camera = Scene.Camera;
		if ( !_screenGlow.IsValid() || !camera.IsValid() ) return;

		// The PCF's screen-space child fades by camera distance from its control point.
		var age = CloudDuration - CloudEnd;
		var distance = camera.WorldPosition.Distance( WorldPosition + Vector3.Up * 32 );
		var falloff = ((384 - distance) / (384 - 80)).Clamp( 0, 1 );
		var fade = (age / 0.2f).Clamp( 0, 1 ) * (ScreenGlowDuration - age).Clamp( 0, 1 );
		if ( falloff <= 0 || fade <= 0 ) return;

		using var painter = camera.BeginHud();
		painter.BlendMode = BlendMode.Lighten;
		painter.Texture( _screenGlow, new Rect( Vector2.Zero, camera.ScreenRect.Size ), ScreenGlowTint.WithAlpha( fade * falloff * (192f / 255) ) );
	}
}
