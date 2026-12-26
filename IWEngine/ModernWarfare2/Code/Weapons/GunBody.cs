namespace ModernWarfareTwo;

/// <summary>The gun that everyone but its holder sees.</summary>
[Hide]
public sealed class GunBody : BaseWeaponModel
{
	GunKind _kind;
	/// <summary>The one in the other hand, or null.</summary>
	internal SkinnedModelRenderer Left { get; set; }
	internal GameObject LeftMuzzle { get; set; }
	/// <summary>That one shoots now.</summary>
	internal bool ShootsLeft { get; set; }
	internal GameObject Muzzle => ShootsLeft && LeftMuzzle.IsValid() ? LeftMuzzle : MuzzleGameObject;

	protected override void OnDestroy()
	{
		if ( Left.IsValid() ) Left.GameObject.Destroy();
		base.OnDestroy();
	}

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
		var (muzzle, side) = (Muzzle, ShootsLeft && Left.IsValid() ? Left : Renderer);
		EffectSystem.PlayOn( Scene, _kind.Weapon.WorldFlash, () => muzzle.IsValid() ? muzzle.WorldTransform.WithScale( 1 ) : null );
		if ( !_kind.Launches && side.IsValid() && side.TryGetBoneTransform( "tag_brass", out var brass ) ) EffectSystem.Play( Scene, _kind.Weapon.WorldBrass, brass.WithScale( 1 ) );
	}
}
