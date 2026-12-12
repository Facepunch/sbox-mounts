namespace GoldSrc.HalfLife;

[Hide]
public sealed class ProjectileTrail : Component
{
	internal static void Attach( GameObject projectile, GameMount mount, string name, string sprite, float life, float halfWidth, Color tint )
	{
		var go = new GameObject( projectile, false, name ) { NetworkMode = NetworkMode.Never };
		var trail = go.AddComponent<TrailRenderer>();
		go.AddComponent<ProjectileTrail>();
		trail.LifeTime = life;
		trail.PointDistance = 32;
		trail.MaxPoints = 256;
		trail.Width = 2 * halfWidth;
		trail.Color = new Gradient( new Gradient.ColorFrame( 0, tint ), new Gradient.ColorFrame( 1, tint.WithAlpha( 0 ) ) );
		trail.Opaque = false;
		trail.BlendMode = BlendMode.Lighten;
		if ( sprite is not null ) trail.Texturing = TrailTextureConfig.Default with { Material = mount.GetTrailMaterial( sprite ), WorldSpace = true, UnitsPerTexture = 32 };
		go.Enabled = true;
	}

	public override void OnParentDestroy()
	{
		var trail = GetComponent<TrailRenderer>( true );
		if ( !trail.IsValid() ) return;

		// Let the existing points fade in world space after impact.
		GameObject.SetParent( null, true );
		trail.Emitting = false;
		GameObject.AddComponent<TemporaryEffect>().DestroyAfterSeconds = trail.LifeTime;
	}
}
