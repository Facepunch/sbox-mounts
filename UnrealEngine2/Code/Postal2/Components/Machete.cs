using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Machete : BloodMeleeWeapon
{
	[Property] public bool AimDirectedSwings { get; set; }
	[Property] public GameObject Projectile { get; set; }
	[Property] public string CatchSoundPath { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnBladeAwayChanged ) )] public bool BladeAway { get; private set; }
	TimeUntil? release;
	public override bool CanPrimaryAttack() => release is null && !BladeAway && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => release is null && !BladeAway && (Projectile.IsValid() || SecondarySwings is { Length: > 0 }) && base.CanSecondaryAttack();

	public override void SecondaryAttack()
	{
		if ( !Projectile.IsValid() ) { base.SecondaryAttack(); return; }
		SetNextFire( SecondaryDelay );
		release = SecondaryContact;
		PlaySwing( "b_attack2", 0, true, SecondaryDelay );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( release is not { } remaining || remaining > 0 ) return;
		release = null;
		if ( IsActive ) Throw( AimRay.Forward );
	}

	void OnBladeAwayChanged( bool previous, bool away )
	{
		if ( WorldModel.IsValid() && WorldModel.GetComponentInChildren<ModelRenderer>() is { } renderer )
			renderer.Enabled = !away;
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( BladeAway ) OnBladeAwayChanged( false, true );
	}

	protected override void OnHolstered()
	{
		release = null;
		base.OnHolstered();
	}

	protected override bool OnDrop() => !BladeAway && base.OnDrop();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Throw( Vector3 direction )
	{
		if ( !IsActive || BladeAway || !Projectile.IsValid() || !(direction.LengthSquared is > 0.99f and < 1.01f) ) return;
		if ( GameObject.PrefabInstanceSource is not { Length: > 0 } source ) return;
		var root = Projectile.Clone( ThrowOrigin( direction, Holder is PlayerController player ? player.BodyRadius : 0 ) );
		var blade = root.GetComponent<ThrownMachete>();
		blade.Weapon = this;
		blade.Launch( Attacker, direction, GameObject.GetPrefab( source ) );
		BladeAway = true;
		root.NetworkSpawn();
	}

	internal void Catch()
	{
		BladeAway = false;
		PlayCatch();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayCatch()
	{
		if ( Application.IsDedicatedServer || !IsActive ) return;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "blade_caught" );
		if ( LoadSample( CatchSoundPath ) is { } sample && Sound.PlayFile( sample ) is { } sound && sound.IsValid() )
			sound.Position = Attacker.WorldPosition;
	}

	protected override SwingAnimation PickSwing( SwingAnimation[] swings )
	{
		if ( !AimDirectedSwings || swings.Length != 4 ) return base.PickSwing( swings );
		var hit = BulletTrace( AimRay, Owner.IsValid() ? PlayerRange : NpcRange, 0 ).Run();
		if ( hit.Hitbox?.Tags is not { } tags ) return base.PickSwing( swings );
		if ( tags.Contains( "head" ) || tags.Contains( "left_leg" ) || tags.Contains( "right_leg" ) )
			return swings[Game.Random.Int( 2, 3 )];
		if ( tags.Contains( "chest" ) || tags.Contains( "stomach" ) ) return swings[Game.Random.Int( 0, 1 )];
		return base.PickSwing( swings );
	}

	protected override void ApplyHit( SceneTraceResult hit ) =>
		ShootBullet( hit, Networking.IsActive ? MultiplayerDamage ?? Damage : Damage, 0, ["melee", "slash"], hitboxTags: false );
}
