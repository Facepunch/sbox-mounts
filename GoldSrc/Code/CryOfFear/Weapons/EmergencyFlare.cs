using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Title( "Emergency Flares" ), Category( "Cry of Fear" )]
[WeaponPickup( "flare", "flares", 5, WeaponBucket.Equipment, 3, SelectionBucket = 2, Weight = 1, ModelDirectory = "models/weapons/flare", Mount = "cof" )]
public sealed class EmergencyFlare : MeleeWeapon
{
	const float StrikeFrame = 11f / 30;
	const float IgniteDelay = 0.86f;
	const float ThrowRelease = 0.5f;
	const float ThrowEnd = 0.9f;
	const float UseTime = 1.5f;
	const float RedrawTime = 24f / 30;

	enum Action { None, Strike, Ignite, Throw, FinishThrow, Discard }

	[Sync( SyncFlags.FromHost )] internal bool Burning { get; private set; }
	[Sync( SyncFlags.FromHost )] internal bool Spent { get; private set; }
	[Sync( SyncFlags.FromHost )] internal TimeUntil BurnEnds { get; private set; }

	Action _action;
	TimeUntil _actionAt, _nextUse, _pickupAt;
	BaseInventoryItem _switchAfterThrow;
	FlareEffects _effects;

	internal override float StrikeDelay => 0.3f;
	internal override Angles StrikePunch => default;
	internal override string SwingSample => "weapons/mobile/punch_swing.wav";
	internal override string WorldModelPath => "models/weapons/flare/w_flare.mdl";
	internal override string DeploySequence => Burning ? "draw_lit" : "flare_draw";
	internal override (string Name, float? Delay) IdleAnimation => (Burning ? "flare_idle_lit" : "flare_idle", null);
	internal override string ImpactSample( bool flesh ) => "weapons/mobile/punch_smack.wav";

	internal override void Configure()
	{
		base.Configure();
		UsesAmmo = true;
		StartingAmmo = 1;
		HoldType = WeaponHolds.Throwable;
		PrimaryAutomatic = false;
		DeployTime = RedrawTime;
		PrimaryDelay = UseTime;
		SecondaryDelay = 1.16f;
		Ballistics = new() { Damage = 5, Range = 32, Radius = 0 };
	}

	public override bool CanPrimaryAttack() => !Spent && !IsBusy && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !Spent && !IsBusy && HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override void DryFire() { }

	bool IsBusy => _action != Action.None || _nextUse > 0;

	public override void PrimaryAttack() => BeginUse();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginUse()
	{
		if ( !IsActive || !IsHeld || Spent || IsBusy || !HasPrimaryAmmo() ||
			!Owner.IsValid() || MapState.PlayerVitals( Owner ) is not { Health: > 0 } ) return;
		if ( Burning ) BeginThrow();
		else StartAction( Action.Strike, StrikeFrame, "flare_ignite", UseTime );
	}

	public override void SecondaryAttack()
	{
		var prefix = Burning ? "melee_lit" : "melee_unlit";
		BeginSwing( TraceSwing( AimRay ).Hit ? prefix : $"{prefix}_miss", Ballistics.Damage, SecondaryDelay );
		SetNextFire( SecondaryDelay );
	}

	void BeginThrow() => StartAction( Action.Throw, ThrowRelease, "flare_throw", UseTime );

	void StartAction( Action action, float delay, string sequence, float cooldown )
	{
		_action = action;
		_actionAt = delay;
		_nextUse = cooldown;
		PlayAction( sequence, cooldown );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayAction( string sequence, float cooldown )
	{
		if ( IsProxy ) return;
		SetNextFire( cooldown );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence, idleAfter: cooldown );
	}

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		!Spent && _pickupAt <= 0 && base.OnCanPickup( inventory );

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( Burning ) DeployTime = 29f / 30;
	}

	protected override bool OnHolstering( BaseInventoryItem next )
	{
		if ( IsBusy || NextPrimaryFire > 0 ) return false;
		if ( !Burning ) return base.OnHolstering( next );
		_switchAfterThrow = next;
		BeginThrow();
		return false;
	}

	protected override void OnHolstered()
	{
		_action = Action.None;
		_switchAfterThrow = null;
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost )
		{
			if ( Burning && BurnEnds <= 0 ) BurnOut();
			if ( _action != Action.None && _actionAt <= 0 ) FinishAction();
		}
		if ( !Application.IsDedicatedServer ) UpdateEffects();
	}

	void FinishAction()
	{
		var action = _action;
		_action = Action.None;
		if ( !IsActive || !Owner.IsValid() ) return;
		switch ( action )
		{
			case Action.Strike:
				ShowStrike( Game.Random.Int( 1, 2 ) );
				_action = Action.Ignite;
				_actionAt = IgniteDelay - StrikeFrame;
				break;
			case Action.Ignite:
				Burning = true;
				BurnEnds = SuitItem.Skill switch { >= 4 => 30, 3 => 60, 2 => 90, _ => 120 };
				ContentMount?.NpcAudio.Emit( "weapons/flare/flare_ignite.wav", Owner.EyePosition, attenuation: 0.8f );
				break;
			case Action.Throw:
				Throw();
				break;
			case Action.FinishThrow:
			case Action.Discard:
				FinishUse();
				break;
		}
	}

	void Throw()
	{
		var eye = Owner.EyeTransform;
		var clearance = Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * 10 )
			.IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger" ).Run();
		var origin = clearance.Hit ? clearance.EndPosition + clearance.Normal : clearance.EndPosition;
		var thrown = WeaponPickupLoader.SpawnDrop<EmergencyFlare>( new Transform( origin, eye.Rotation ) );
		if ( !thrown.IsValid() || !TakePrimaryAmmo() )
		{
			thrown?.GameObject.Destroy();
			return;
		}

		thrown.Burning = Burning;
		thrown.Spent = Spent;
		thrown.BurnEnds = BurnEnds;
		thrown._pickupAt = 0.5f;
		var body = thrown.GetComponent<Rigidbody>();
		body.EnhancedCcd = true;
		body.Velocity = eye.Forward * 400 + Owner.Velocity;
		body.AngularVelocity = Vector3.Zero;
		ContentMount?.NpcAudio.Emit( $"weapons/flare/flare_movement{Game.Random.Int( 1, 2 )}.wav", origin, attenuation: 0.8f );
		Burning = false;
		Spent = false;
		_action = Action.FinishThrow;
		_actionAt = ThrowEnd - ThrowRelease;
	}

	void BurnOut()
	{
		Burning = false;
		Spent = true;
		if ( _action == Action.Throw || !IsActive || !IsHeld ) return;
		TakePrimaryAmmo();
		StartAction( Action.Discard, 19f / 30, "discard", UseTime );
	}

	void FinishUse()
	{
		var inventory = Inventory;
		var next = _switchAfterThrow;
		_switchAfterThrow = null;
		Spent = false;
		DeployTime = RedrawTime;
		if ( !HasPrimaryAmmo() ) inventory.Remove( this );
		else PlayAction( "flare_draw", System.MathF.Max( RedrawTime, _nextUse ) );
		if ( next.IsValid() && next.Inventory == inventory )
		{
			_nextUse = 0;
			SetNextFire( 0 );
			inventory.Switch( next );
		}
	}

	void UpdateEffects()
	{
		if ( !Burning || IsHeld && !IsActive )
		{
			_effects?.Stop();
			return;
		}

		(_effects ??= new FlareEffects( GameObject )).Update( ContentMount, FlamePosition() );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowStrike( int sample )
	{
		if ( Application.IsDedicatedServer || ContentMount is not { } mount ) return;
		var position = FlamePosition();
		NpcAudio.Play( mount.NpcAudio.Find( $"weapons/flare/flare_strike{sample}.wav" ), position, attenuation: 0.8f );
		FlareEffects.Strike( mount, position );
	}

	Vector3 FlamePosition()
	{
		var renderer = IsHeld
			? (IsProxy || Owner is not { ThirdPerson: false } ? WorldModel : ViewModel)?.GetComponent<SkinnedModelRenderer>()
			: GetComponent<SkinnedModelRenderer>();
		return renderer?.GetAttachment( "attachment1" )?.Position ??
			(Owner.IsValid() ? Owner.EyePosition + Owner.EyeTransform.Forward * 15 : WorldPosition);
	}

	protected override void OnDisabled()
	{
		_effects?.Stop();
		base.OnDisabled();
	}
}
