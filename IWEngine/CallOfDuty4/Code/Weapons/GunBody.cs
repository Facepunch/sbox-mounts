namespace ModernWarfare;

/// <summary>The gun that everyone but its holder sees.</summary>
[Hide]
public sealed class GunBody : BaseWeaponModel
{
	GunKind _kind;

	internal void Start( GunKind kind )
	{
		_kind = kind;
		GunHit.Prepare( kind );
		// Bullets have the streaks of the game
		TracerEffect = null;
		// Sandbox has a flash for all guns, but silencers hide it
		if ( kind.Weapon.Silenced || EffectSystem.Has( kind.Weapon.WorldFlash ) ) MuzzleEffect = null;
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		base.OnAttack( hitPoint, origin );
		if ( _kind is null ) return;
		EffectSystem.PlayOn( Scene, _kind.Weapon.WorldFlash, () => MuzzleGameObject.IsValid() ? MuzzleGameObject.WorldTransform.WithScale( 1 ) : null );
		if ( !_kind.Launches && Renderer.IsValid() && Renderer.TryGetBoneTransform( "tag_brass", out var brass ) ) EffectSystem.Play( Scene, _kind.Weapon.WorldBrass, brass.WithScale( 1 ) );
	}
}
