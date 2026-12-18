namespace Source1.Tf2;

/// <summary>
/// Engineer wrench. Structure copied from Css/Knife.cs. Hitting a friendly (RED) sentry or dispenser
/// services it through <see cref="IEngineerBuilding.RequestService"/>; anything else takes melee damage.
///
/// NOT VERIFIED (check these first if something looks wrong):
///   - (MeleeWeapon resolves fine; it already has Damage/Range/SwingDelay/SwingEffects, hence the renamed members here)
///   - world/view model paths, hold type, and the Weapon_Wrench.* sound names
///   - OnEquipped runs on the host in single-player; metal is granted there once per wrench
/// </summary>
[Title( "Wrench" )]
[Category( "Team Fortress 2" )]
public sealed class Wrench : MeleeWeapon, ITf2HeldWeapon
{
	string ITf2HeldWeapon.AnimationSet => "MELEE";

	static readonly BBox SwingHull = new( new Vector3( -16, -16, -18 ), new Vector3( 16, 16, 18 ) );

	[Property] public float SwingForce { get; set; } = 1000f;

	const float HitDamage = 65;
	const float ReachRange = 48;
	const float CycleTime = 0.8f;


	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Wrench>( 2, "wrench", "Wrench",
			"models/weapons/w_models/w_wrench.mdl", "models/weapons/v_models/v_wrench_engineer.mdl", w =>
			{
				w.DisplayName = "Wrench";
				w.HoldType = "knife";
				w.UsesAmmo = false;
				w.UsableByNpcs = false;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	internal override bool ShouldPlayIdle => true;
	/// <summary>TF2's pickup reach: how far from the eyes a building can be picked up with attack2.</summary>
	const float PickupRange = 150;

	public override bool CanSecondaryAttack() => Owner.IsValid() && !IsDeploying;

	/// <summary>Attack2 at one of your own buildings packs it up to carry, as in TF2.</summary>
	public override void SecondaryAttack()
	{
		SetNextSecondaryFire( 0.5f );
		var aim = AimRay;
		var tr = Scene.Trace.Ray( aim, PickupRange ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger" ).Run();
		if ( BuildingOf( tr.GameObject ) is Component building ) BuildPda.RequestPickup( building.GameObject );
	}
	public override void PrimaryAttack() => Swing();

	protected override void OnEquipped()
	{
		base.OnEquipped();
	}

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		MetalHud.Draw( painter, Scene.Camera, Owner );
	}

	[Rpc.Host]
	static void RemoveSapper( Tf2Sapper sapper )
	{
		if ( sapper.IsValid() ) sapper.TakeHit( 65 );
	}

	static IEngineerBuilding BuildingOf( GameObject hit )
	{
		if ( !hit.IsValid() ) return null;
		if ( hit.GetComponentInParent<Dispenser>() is { } dispenser ) return dispenser;
		if ( hit.GetComponentInParent<Teleporter>() is { } teleporter ) return teleporter;
		return hit.GetComponentInParent<SentryGun>();
	}

	void Swing()
	{
		var aim = AimRay;
		var trace = Scene.Trace.Ray( aim, ReachRange )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "trigger" );
		var tr = trace.Run();
		if ( !tr.Hit ) tr = trace.Size( SwingHull ).Run();

		SetNextPrimaryFire( CycleTime );
		SetNextSecondaryFire( CycleTime );
		// TF2 rolls a melee crit for the whole swing, before it knows what it hits.
		// The shared TF2 roll: 15% for melee, rising to 60% with the damage dealt in the last 20 seconds.
		var crit = Tf2Damage.RollCrit( AimIgnoreRoot, Tf2WeaponProfile.Melee ) == Tf2Crit.Full;
		WrenchSwingEffects( new ShotEffect( tr.HitPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, aim.Position ), crit );

		// A building of your own team gets serviced instead of hit. The other team's take damage like anything else.
		if ( BuildingOf( tr.GameObject ) is { } building && building.Blue == Tf2Teams.IsBlue( Owner ) )
		{
			// A wrench knocks a sapper off first: 65 a hit against its 100.
			if ( Tf2Sapper.On( (building as Component).GameObject ) is { } sapper )
			{
				RemoveSapper( sapper );
				return;
			}
			building.RequestService( AimIgnoreRoot );
			return;
		}

		tr.Direction = aim.Forward;
		var damage = Tf2Damage.Scale( HitDamage, 0, Tf2WeaponProfile.Melee, crit ? Tf2Crit.Full : Tf2Crit.None );
		ShootBullet( tr, damage, SwingForce, hitboxTags: false );
		if ( tr.Hit ) Tf2Damage.RecordDamage( AimIgnoreRoot, damage, crit ? Tf2Crit.Full : Tf2Crit.None );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void WrenchSwingEffects( ShotEffect shot, bool crit )
	{
		// TF2 viewmodels use the same swing for hits and misses and have no separate miss animation. The view model plays
		// nothing for a miss it has no clip for, so always tell it the swing hit; it only uses this to pick the clip.
		if ( WeaponModel is SourceViewModel view ) view.OnAttack( shot.HitPosition, shot.Origin );
		else WeaponModel?.OnAttack( shot.Hit ? shot.HitPosition : null, shot.Origin );
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;

		var isBuilding = BuildingOf( shot.HitObject ) is { } building && building.Blue == Tf2Teams.IsBlue( Owner );
		if ( isBuilding ) return; // the building plays its own success/failure sound
		if ( crit )
		{
			// The crit whoosh on the swing, and the crit hit and "CRITICAL HIT!!!" text on a player or NPC.
			if ( Sounds.Sound( "Weapon_Wrench.MissCrit", "tf2" ) is { } whoosh ) GameObject.PlaySound( whoosh );
			var victim = shot.Hit && (shot.HitObject.GetComponentInParent<PlayerController>().IsValid() || Npcs.HealthOf( shot.HitObject ) is not null);
			if ( victim )
			{
				if ( Sounds.Sound( "TFPlayer.CritHit", "tf2" ) is { } hit ) Sound.Play( hit, shot.HitPosition );
				MountedEffects.Spawn( "crit_text", new Transform( shot.HitPosition + Vector3.Up * 16 ), "tf2" );
			}
		}
		var name = !shot.Hit ? "Weapon_Wrench.Miss"
			: shot.HitObject.GetComponentInParent<PlayerController>().IsValid() ? "Weapon_Wrench.HitFlesh" : "Weapon_Wrench.HitWorld";
		if ( Sounds.Sound( name, "tf2" ) is { } sound ) GameObject.PlaySound( sound );
	}
}
