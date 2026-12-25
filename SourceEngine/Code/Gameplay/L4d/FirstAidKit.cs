using System;

namespace Source1.L4d;

public sealed class FirstAidKit : Weapon
{
	internal const int HealSelf = 1, HealFriend = 2;
	internal const float Duration = 5;
	const float TreatmentReach = 100;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnTreatmentChanged ) )] GameObject TreatmentTarget { get; set; }
	SoundHandle _bandaging;
	TimeUntil _finish;
	Vector3 _patientContact;
	internal bool TreatingSelf => TreatmentTarget.IsValid() && TreatmentTarget == Inventory?.GameObject;
	internal override bool UseDefaultMuzzleFlash => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => BeginTreatment( true );
	public override void SecondaryAttack() => BeginTreatment( false );

	void OnTreatmentChanged( GameObject previous, GameObject target )
	{
		_bandaging?.Stop();
		if ( !Application.IsDedicatedServer && target.IsValid() && Sounds.Sound( "Player.BandagingWounds", MountContent.OfWeapon( this ) ) is { } sound )
			_bandaging = GameObject.PlaySound( sound );
	}

	protected override void OnDisabled()
	{
		_bandaging?.Stop();
		base.OnDisabled();
	}

	GameObject Patient( bool self, out Vector3 contact )
	{
		contact = default;
		if ( !Inventory.IsValid() || Inventory.ActiveItem != this ) return null;
		if ( self ) return Inventory.GameObject;
		var aim = Owner.IsValid() ? Owner.EyeTransform.ForwardRay : AimRay;
		var hit = Scene.Trace.Ray( aim, TreatmentReach )
			.IgnoreGameObjectHierarchy( Inventory.GameObject ).WithoutTags( "trigger" ).Run();
		contact = hit.EndPosition;
		return hit.GameObject?.GetComponentInParent<PlayerController>()?.GameObject
			?? hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginTreatment( bool self )
	{
		if ( TreatmentTarget.IsValid() ) return;
		var target = Patient( self, out var contact );
		if ( !target.IsValid() || L4d2.SurvivorDown.IsDown( target ) || Npcs.HealthOf( target ) is not { Health: > 0 } health
			|| !self && target.GetComponent<Sandbox.Npcs.BaseNpc>()?.GetDisposition( AimIgnoreRoot ) == Sandbox.Npcs.Disposition.Hostile )
		{
			if ( !self ) GetComponent<SurvivorShove>().StartOnHost();
			return;
		}
		var permanent = target.GetComponent<TemporaryHealth>()?.PermanentHealth( health ) ?? health.Health;
		if ( permanent >= health.MaxHealth ) return;
		if ( !self ) _patientContact = target.WorldTransform.PointToLocal( contact );
		_finish = Duration;
		TreatmentTarget = target;
	}

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		if ( !Application.IsDedicatedServer && TreatingSelf )
			body.GetOrAddComponent<BandageEffects>().Kit = this;
		body.Animation.Parameters.TrySet( "holdtype_pose", TreatmentTarget.IsValid() ? (TreatingSelf ? HealSelf : HealFriend) : 0 );
	}

	protected override void Think()
	{
		base.Think();
		if ( Input.Released( "attack1" ) ) CancelTreatment( true );
		if ( Input.Released( "attack2" ) ) CancelTreatment( false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void CancelTreatment( bool self )
	{
		if ( self == TreatingSelf ) TreatmentTarget = null;
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) TreatmentTarget = null;
		Holder?.Renderer?.Animation.Parameters.TrySet( "holdtype_pose", 0 );
		base.OnHolstered();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !TreatmentTarget.IsValid() ) return;
		var target = TreatmentTarget;
		if ( L4d2.SurvivorDown.IsDown( target ) || !CanContinueTreatment( target ) || Npcs.HealthOf( target ) is not { Health: > 0 } health )
		{
			TreatmentTarget = null;
			return;
		}
		if ( _finish > 0 ) return;
		TreatmentTarget = null;
		var buffer = target.GetComponent<TemporaryHealth>();
		var permanent = buffer?.PermanentHealth( health ) ?? health.Health;
		if ( permanent >= health.MaxHealth ) return;
		buffer?.Clear();
		if ( target.GetComponent<L4d2.SurvivorDown>() is { } survivor ) survivor.Strikes = 0;
		health.Health = permanent + Math.Min( 100, MathF.Floor( (health.MaxHealth - permanent) * 0.8f ) );
		Inventory.Remove( this );
	}

	bool CanContinueTreatment( GameObject target )
	{
		if ( !Inventory.IsValid() || Inventory.ActiveItem != this ) return false;
		if ( target == Inventory.GameObject ) return true;

		// During bandaging the survivor can face away from the patient.
		var eye = Owner.IsValid() ? Owner.EyeTransform.Position : AimRay.Position;
		var point = target.WorldTransform.PointToWorld( _patientContact );
		if ( eye.Distance( point ) > TreatmentReach ) return false;
		return !Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( Inventory.GameObject )
			.IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger" ).Run().Hit;
	}
}
