using GoldSrc.HalfLife;

namespace GoldSrc.CrackLifeAnniversary;

[Title( "Wrench" ), Category( "Crack-Life: Anniversary" )]
[WeaponPickup( "wrench", "9mm", 250, WeaponBucket.Melee, 1, SelectionBucket = 1, Weight = 250, Mount = "clanniversary" )]
public sealed class Wrench : ClassicCrowbar
{
	const int BuildCost = 100;
	const int RepairCost = 25;
	const string SentryPrefab = "mount://clanniversary/entities/npcs/monster_builtsentry.prefab";
	TimeUntil _nextBuild, _nextRepair;
	SpriteRenderer _placementSpot;

	internal override string WorldModelPath => "models/p_crowbar.mdl";
	public override bool ShouldAvoid => false;

	internal override void Configure()
	{
		base.Configure();
		UsesAmmo = true;
		StartingAmmo = BuildCost;
		PrimaryDelay = 0.5f;
		SecondaryDelay = 2;
		SecondaryAutomatic = false;
	}

	// The reserve is for construction. The wrench can still swing without rounds.
	public override bool HasPrimaryAmmo() => true;
	public override bool HasSecondaryAmmo() => Ammo1 >= BuildCost;
	internal override float SwingDamage( bool fresh ) => Ballistics.Damage * (fresh || Networking.MaxPlayers > 1 ? 1 : 0.5f);

	internal override float? HandleSwingHit( SceneTraceResult hit )
	{
		if ( hit.GameObject?.GetComponentInParent<BuiltSentry>() is not { IsValid: true } ) return null;
		RepairSentry();
		return 1;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void RepairSentry()
	{
		if ( !IsActive || !Owner.IsValid() || _nextRepair > 0 ) return;
		_nextRepair = 1;
		var hit = TraceSwing( Owner.EyeTransform.ForwardRay );
		if ( hit.GameObject?.GetComponentInParent<BuiltSentry>() is not { IsValid: true, Health: > 0 } sentry ||
			sentry.Health >= sentry.MaxHealth || !TakePrimaryAmmo( RepairCost ) ) return;

		sentry.Health = sentry.MaxHealth;
		ContentMount?.NpcAudio.Emit( "items/gunpickup3.wav", sentry.WorldPosition );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( shot.HitObject?.GetComponentInParent<BuiltSentry>() is not { IsValid: true } )
		{
			base.OnShootEffects( shot );
			return;
		}

		PostWeaponEvent( WeaponEvents.Attack );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "attack2hit" );
		PlaySample( "weapons/cbar_hit2.wav", 0.6f, Game.Random.Int( 98, 101 ) / 100f );
	}

	public override void SecondaryAttack() => DeploySentry();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void DeploySentry()
	{
		if ( !IsActive || !Owner.IsValid() || _nextBuild > 0 || Ammo1 < BuildCost ||
			WaterBody.Find( Scene, Owner.EyePosition ).IsValid() ) return;

		var floor = TracePlacement();
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z <= 0.25f ) return;

		var eye = Owner.EyeTransform;
		var forward = eye.Forward.WithZ( 0 ).Normal;
		if ( forward.IsNearlyZero() ) return;
		var position = floor.EndPosition + Vector3.Up;
		var clearance = Scene.Trace.Box( BuiltSentry.PlacementHull, position, position + Vector3.Up )
			.IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger" ).Run();
		if ( clearance.Hit || clearance.StartedSolid ) return;

		var prefab = GameObject.GetPrefab( SentryPrefab );
		if ( !prefab.IsValid() || !TakePrimaryAmmo( BuildCost ) ) return;

		_nextBuild = SecondaryDelay;
		var sentry = prefab.Clone( new Transform( position, Rotation.LookAt( forward ) ) );
		sentry.GetComponent<BuiltSentry>().Toss( eye.Forward * 128 );
		sentry.NetworkSpawn( true, null );
		ContentMount?.NpcAudio.Emit( "weapons/mine_deploy.wav", position );
		ContentMount?.NpcAudio.Emit( "weapons/construct.wav", position );
		ShowBuild();
	}

	SceneTraceResult TracePlacement()
	{
		var eye = Owner.EyeTransform;
		var waist = Owner.WorldPosition + Vector3.Up * (Owner.CurrentHeight * 0.5f);
		var trace = Scene.Trace.IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger" );
		var forward = trace.Ray( waist, waist + eye.Forward.WithZ( 0 ) * 100 ).Run();
		return trace.Ray( forward.EndPosition, forward.EndPosition - eye.Rotation.Up * 500 ).Run();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		if ( !IsActive || !Owner.IsValid() )
		{
			if ( _placementSpot.IsValid() ) _placementSpot.Enabled = false;
			return;
		}

		var floor = TracePlacement();
		if ( !_placementSpot.IsValid() )
			_placementSpot = LaserSpot.Create( GameObject, ContentMount, "Wrench placement spot" );
		if ( !_placementSpot.IsValid() ) return;
		_placementSpot.Enabled = floor.Hit && !floor.StartedSolid;
		_placementSpot.WorldPosition = floor.EndPosition + floor.Normal * 0.5f;
	}

	protected override void OnHolstered()
	{
		if ( _placementSpot.IsValid() ) _placementSpot.Enabled = false;
		base.OnHolstered();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBuild()
	{
		SetNextPrimaryFire( 0.5f );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "attack1" );
		PostWeaponEvent( WeaponEvents.Attack );
	}
}
