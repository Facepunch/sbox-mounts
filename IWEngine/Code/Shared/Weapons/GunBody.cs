namespace IWEngine;

/// <summary>The gun that everyone but its holder sees.</summary>
[Hide]
public sealed class GunBody : BaseWeaponModel
{
	IWMount _game;
	IGunInfo _kind;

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

	internal void Start( IWMount game, IGunInfo kind )
	{
		(_game, _kind) = (game, kind);
		// Bullets have the streaks of the game
		TracerEffect = null;
		// Sandbox has a flash for all guns, but silencers hide it
		if ( kind.HidesFlash ) MuzzleEffect = null;
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		base.OnAttack( hitPoint, origin );
		if ( _kind is null ) return;
		var (muzzle, side) = (Muzzle, ShootsLeft && Left.IsValid() ? Left : Renderer);
		EffectSystem.PlayOn( _game, Scene, _kind.WorldFlash, () => muzzle.IsValid() ? muzzle.WorldTransform.WithScale( 1 ) : null, _kind.FlashTime );
		if ( _kind.WorldShell is { } shell && side.IsValid() && side.TryGetBoneTransform( "tag_brass", out var brass ) ) EffectSystem.Play( _game, Scene, shell, brass.WithScale( 1 ) );
	}
}
