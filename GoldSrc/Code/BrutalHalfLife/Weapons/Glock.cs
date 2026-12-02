using System;
using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Glock" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "9mmhandgun", "9mm", 250, WeaponBucket.Sidearm, 0, PickupModel = "w_weapon", SelectionBucket = 1, Weight = 10, PreviewPitch = 90, Mount = "bhl" )]
public sealed class Glock : BrutalFirearm
{
	const int SuppressorPickupBody = 12;

	[Property, Sync( SyncFlags.FromHost ), Change( nameof( PickupBodyChanged ) )]
	public bool IncludesSuppressor { get; set; }

	bool _deployedBefore;

	GlockSuppressor Suppressor => Owner?.GetComponent<GlockSuppressor>();
	public bool HasSuppressor => Suppressor.IsValid();
	public bool Suppressed => Suppressor?.Attached == true;
	string EmptySuffix => Clip1 == 0 ? "_EMPTY" : "";
	string SuppressedSuffix => Suppressed ? "_SIL" : "";

	internal override string WorldModelPath => "models/p_weapon.mdl";
	internal override string DeploySequence => (_deployedBefore ? "GLOCK_DEPLOY" : "GLOCK_FIRST_DEPLOY") + EmptySuffix + SuppressedSuffix;
	internal override string ShotSequence => (Clip1 == 0 ? "GLOCK_FIRE_LAST" : $"GLOCK_FIRE{Game.Random.Int( 1, 3 )}") + SuppressedSuffix;
	internal override string ShotSound => Suppressed
		? (Game.Random.Int( 0, 1 ) == 0 ? "weapons/pl_gun1.wav" : "weapons/pl_gun2.wav")
		: "weapons/pl_gun3.wav";
	internal override string ReloadSequence => "GLOCK_RELOAD" + EmptySuffix + SuppressedSuffix + "_N";
	internal override float IdleAfterReloadStart => Game.Random.Float( 10, 15 );
	internal override (string Name, float? Delay) IdleAnimation =>
		($"GLOCK_IDLE{Game.Random.Int( 1, 3 )}" + EmptySuffix + SuppressedSuffix, Game.Random.Float( 10, 15 ));
	internal override int PlayerMuzzleFlash => Suppressed ? -1 : 21;
	internal override Vector2 PelletSpread => Vector2.One * (Suppressed ? 0.01745f : 0.02618f);

	internal override bool UsesViewSequence( string name ) =>
		name.StartsWith( "GLOCK_IDLE", StringComparison.Ordinal ) ||
		name.StartsWith( "GLOCK_FIRE", StringComparison.Ordinal ) ||
		name.StartsWith( "GLOCK_DRY_FIRE", StringComparison.Ordinal ) ||
		name.StartsWith( "GLOCK_DEPLOY", StringComparison.Ordinal ) ||
		name.StartsWith( "GLOCK_FIRST_DEPLOY", StringComparison.Ordinal ) ||
		name.StartsWith( "GLOCK_ADD_SILENCER", StringComparison.Ordinal ) ||
		name.StartsWith( "GLOCK_DETACH_SILENCER", StringComparison.Ordinal ) ||
		(name.StartsWith( "GLOCK_RELOAD", StringComparison.Ordinal ) && name.EndsWith( "_N", StringComparison.Ordinal ));

	internal override void Configure()
	{
		HoldType = WeaponHolds.Pistol;
		Handedness = WeaponHandedness.Right;
		ClipMaxSize = 17;
		PrimaryDelay = 0.15f;
		PrimaryAutomatic = false;
		SecondaryDelay = 1.4f;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 8, Range = 8192, Radius = 0 };
	}

	protected override void OnEquipped()
	{
		DeployTime = _deployedBefore ? 0.4f : 1.3f;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_deployedBefore = true;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "leg", 2 );
		renderer.SetBodyGroup( "silencer", Suppressed ? 0 : 1 );
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) =>
		renderer.SetBodyGroup( "weapon", IncludesSuppressor ? SuppressorPickupBody : 1 );

	void PickupBodyChanged( bool before, bool after )
	{
		if ( GetComponent<SkinnedModelRenderer>( true ) is { Model.IsError: false } renderer ) PosePickup( renderer );
	}

	internal void ApplyMapBody( int body ) => IncludesSuppressor = body == SuppressorPickupBody;

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		var player = inventory.GetComponentInParent<PlayerController>();
		if ( !IncludesSuppressor || !player.IsValid() || player.GetComponent<GlockSuppressor>().IsValid() )
			return base.OnAdding( inventory );

		var suppressor = player.GameObject.AddComponent<GlockSuppressor>();
		if ( player.Network.Active ) player.Network.Refresh( suppressor );

		// A suppressor can be collected from a duplicate pistol even with a full reserve.
		var accepted = base.OnAdding( inventory );
		if ( !accepted && GameObject.IsValid() ) GameObject.Destroy();
		return accepted;
	}

	protected override bool OnDrop()
	{
		var attached = Suppressed;
		if ( !base.OnDrop() ) return false;
		IncludesSuppressor = attached;
		return true;
	}

	internal override void OnViewSequenceEvent( Mdl.Event animationEvent, SkinnedModelRenderer renderer )
	{
		// The detach sequence hides the suppressor once it leaves the frame.
		if ( animationEvent.Index == 5015 ) renderer.SetBodyGroup( "silencer", 1 );
	}

	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();

	public override void Reload()
	{
		ReloadTime = Clip1 == 0 ? 1.8f : 1.3f;
		base.Reload();
	}

	public override void DryFire()
	{
		if ( AutoReload && CanReload() )
		{
			Reload();
			return;
		}

		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "GLOCK_DRY_FIRE" + SuppressedSuffix );
		PlaySample( "weapons/glock_empty.wav" );
		SetNextFire( 0.2f );
	}

	public override bool CanSecondaryAttack() => HasSuppressor && base.CanSecondaryAttack();

	public override void SecondaryAttack()
	{
		var suppressor = Suppressor;
		if ( !suppressor.IsValid() ) return;
		suppressor.Attached = !suppressor.Attached;
		SetNextFire( SecondaryDelay );
		if ( suppressor.Attached ) ViewModel?.GetComponent<SkinnedModelRenderer>()?.SetBodyGroup( "silencer", 0 );
		var sequence = suppressor.Attached ? "GLOCK_ADD_SILENCER" : "GLOCK_DETACH_SILENCER";
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence + EmptySuffix, idleAfter: 5 );
	}

	internal override void DrawShotTrail( Vector3 start, Vector3 end ) { }

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) EjectShells( 1, false, "models/shells.mdl" );
	}
}
