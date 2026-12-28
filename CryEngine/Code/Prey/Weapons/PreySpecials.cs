using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;

namespace Prey;

/// <summary>The stun gun. It charges for as long as the trigger's held, and lets it all out as that's let go.</summary>
[Title( "Prey Stun Gun" ), Category( "Prey" ), Icon( "bolt" ), Hide]
public sealed class PreyStunGun : PreyWeapon
{
	/// <summary>How long it takes until it does anything, and until it does all it can.</summary>
	const float Least = 0.5f, Full = 1.5f;

	/// <summary>0 is at rest, 1 charging, and 2 let go.</summary>
	[Sync, Change( nameof( OnCharge ) )] public int Charge { get; private set; }
	TimeSince charged;
	EffectPlayer glow;

	protected override bool WantsPrimaryAttack() => false;
	protected override bool WantsSecondaryAttack() => false;

	protected override void Think()
	{
		if ( Charge != 1 )
		{
			if ( !Input.Pressed( "attack1" ) || IsReloading || NextPrimaryFire > 0 )
				return;
			if ( !HasPrimaryAmmo() )
			{
				DryFire();
				return;
			}
			charged = 0;
			Charge = 1;
			return;
		}
		if ( IsReloading )
			Charge = 0;
		else if ( !Input.Down( "attack1" ) )
		{
			if ( charged >= Least )
				FirePrimary();
			Charge = charged >= Least ? 2 : 0;
		}
	}

	public override bool CanReload() => Charge != 1 && base.CanReload();

	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() )
			return;
		var hit = BulletTrace( AimRay, Ballistics.Range, 6 ).Run();
		ShootBullet( hit, Ballistics.Damage * Math.Clamp( charged / Full, 0.4f, 1 ), Ballistics.Force, new TagSet { "shock" } );
		TimeSinceShoot = 0;
		ShootEffects( new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface ) );
	}

	protected override void OnDisabled()
	{
		glow?.Stop();
		glow = null;
		base.OnDisabled();
	}

	protected override void OnEquipped()
	{
		if ( !IsProxy )
			Charge = 0;
		base.OnEquipped();
	}

	void OnCharge( int before, int after )
	{
		glow?.Stop();
		glow = null;
		if ( after == 1 )
		{
			Show( "fire_in" );
			ShowThen( "charged", LengthOf( "fire_in" ), true );
			glow = Flash( "PlayerWeapons.StunGun.ChragingUpStrength_00", 0 );
		}
		else if ( before == 1 && after == 0 )
			Show( "cancel" );
	}

	protected override void OnShootImpact( in ShotEffect shot ) { }

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( Application.IsDedicatedServer )
			return;
		Show( "fire", 0.03f );
		Flash( Kind.Flash );
		RobotEffects.Bolt( Scene, MuzzleSeen.Position, shot.HitPosition );
		if ( shot.Hit )
			TyphonSpot.Leave( Scene, shot.HitPosition, new[] { "Play_Impact_TaserProjectile" } );
	}

	protected override void OnHolstered()
	{
		base.OnHolstered();
		glow?.Stop();
		if ( !IsProxy )
			Charge = 0;
	}

	private protected override void Sight( Painter painter, Vector2 center )
	{
		base.Sight( painter, center );
		if ( Charge != 1 )
			return;
		using var scope = painter.Scope();
		painter.Fill = Color.Transparent;
		painter.Stroke = Stroke.Solid( charged >= Least ? new Color( 0.55f, 0.85f, 1 ) : Color.White.WithAlpha( 0.5f ), 2 );
		painter.Circle( center, MathX.Lerp( 30, 10, Math.Clamp( charged / Full, 0, 1 ) ) );
	}
}

/// <summary>The Q-Beam. It takes a moment to warm up, and then burns whatever it's held on.</summary>
[Title( "Prey Q-Beam" ), Category( "Prey" ), Icon( "flare" ), Hide]
public sealed class PreyBeam : PreyWeapon
{
	const float Warms = 0.73f, Every = 0.1f;
	static readonly Color Green = new( 0.72f, 1, 0.21f );

	/// <summary>0 is off, 1 warming up, and 2 burning.</summary>
	[Sync, Change( nameof( OnBeam ) )] public int Beam { get; private set; }
	TimeSince since;
	TimeUntil next;
	GameObject end;
	EffectPlayer glow, shine, trail;
	bool inHands;
	PointLight lamp;
	readonly BeamLook ray = new();
	TimeSince burning;
	TimeUntil nextGlow;

	/// <summary>Who has just been hit, to see whether that was the end of them.</summary>
	BaseNpc victim;
	Vector3 victimAt;

	protected override bool WantsPrimaryAttack() => false;
	protected override bool WantsSecondaryAttack() => false;
	public override bool CanReload() => Beam == 0 && base.CanReload();

	protected override void Think()
	{
		bool wants = Input.Down( "attack1" ) && !IsReloading;
		if ( Beam == 0 )
		{
			if ( wants && HasPrimaryAmmo() && NextPrimaryFire <= 0 )
			{
				since = 0;
				Beam = 1;
			}
			else if ( Input.Pressed( "attack1" ) && !HasPrimaryAmmo() && !IsReloading )
				DryFire();
			return;
		}
		if ( !wants || !HasPrimaryAmmo() )
		{
			Beam = 0;
			SetNextPrimaryFire( 0.5f );
			return;
		}
		if ( Beam == 1 && since > Warms )
		{
			Beam = 2;
			next = 0;
		}
		if ( Beam != 2 || !next )
			return;
		next = Every;
		FirePrimary();
	}

	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo( Math.Min( 2, Math.Max( Clip1, 1 ) ) ) )
			return;
		var hit = BulletTrace( AimRay, Ballistics.Range, 4 ).Run();
		if ( hit.Hit && hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<BaseNpc>() is { Health: > 0 } npc )
			(victim, victimAt) = (npc, npc.WorldPosition + Vector3.Up * npc.EyeHeight * 0.55f);
		ShootBullet( hit, Ballistics.Damage * (IsHeld ? Every : PrimaryDelay), Ballistics.Force, new TagSet { "laser", "burn" } );
		TimeSinceShoot = 0;
		if ( !IsHeld )
			ShootEffects( new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface ) );
	}

	/// <summary>Only for one that's been built into something, which has nobody to hold the beam.</summary>
	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( Application.IsDedicatedServer )
			return;
		RobotEffects.Bolt( Scene, MuzzleSeen.Position, shot.HitPosition );
	}

	void OnBeam( int before, int after )
	{
		if ( Application.IsDedicatedServer )
			return;
		glow?.Stop();
		shine?.Stop();
		(glow, shine) = (null, null);
		if ( after == 1 )
		{
			Show( "fire_in", hold: true );
			Hear( "Play_Instalaser_ChargeUp" );
			glow = Flash( Laser + "Warm_Up_00", 0 );
		}
		else if ( after == 2 )
		{
			Show( "fire", loop: true );
			Hear( "Stop_Instalaser_ChargeUp" );
			Hear( "Play_Instalaser_Fire" );
			Shine();
			burning = 0;
			nextGlow = 0;
			if ( PreyGameMount.Current is { } host )
				_ = ray.Prepare( host );
		}
		else
		{
			Show( "fire_out" );
			Hear( "Stop_Instalaser_ChargeUp" );
			Hear( "Stop_Instalaser_Fire" );
			if ( before == 2 )
				Flash( Laser + "Cool_Down_00", 2 );
		}
		if ( after != 2 )
			PutOut();
	}

	const string Laser = "PlayerWeapons.InstaLaser.";

	/// <summary>The light at the end of the barrel, which is another one for the one that holds it than for the rest.</summary>
	void Shine()
	{
		glow?.Stop();
		shine?.Stop();
		inHands = Owner is { ThirdPerson: false };
		glow = Flash( Laser + "FakeGlow_00", 0 );
		shine = Flash( Laser + "InstaLaser_Start", 0, inHands ? 0.42f : 0.55f );
		if ( glow.IsValid() )
			glow.Pinned = true;
		if ( shine.IsValid() )
			shine.Pinned = true;
	}

	void PutOut()
	{
		end?.Destroy();
		if ( lamp.IsValid() )
			lamp.DestroyGameObject();
		(end, lamp, trail) = (null, null, null);
		ray.Remove();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		Finish();
		// To the one that holds it it's drawn once the gun is where it's seen
		if ( !(Mine && Owner is { ThirdPerson: false }) )
			DrawRay();
	}

	private protected override void OnPlaced()
	{
		if ( Mine && Owner is { ThirdPerson: false } )
			DrawRay();
	}

	void DrawRay()
	{
		if ( Beam != 2 || Application.IsDedicatedServer || !IsHeld || PreyGameMount.Current is not { } host )
			return;
		if ( Mine && inHands != (Owner is { ThirdPerson: false }) )
			Shine();
		var hit = BulletTrace( AimRay, Ballistics.Range, 1 ).Run();
		var (from, to) = (MuzzleSeen.Position, hit.EndPosition);
		if ( !end.IsValid() )
		{
			end = new GameObject( true, "Q-Beam end" ) { WorldPosition = to };
			end.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			TyphonEffects.Light( end, Green, 5, 220 );
			TyphonSpot.Put( end, "Play_Impact_InstalaserProjectile" );
		}
		if ( !lamp.IsValid() )
			lamp = TyphonEffects.Light( GameObject, Green, 4, 5 * Space.Metre );
		ray.Draw( Scene, host.Effects.Material, from, to, burning );

		float shakes = 0.85f + 0.3f * MathF.Sin( Time.Now * 43 ) * MathF.Sin( Time.Now * 71 );
		if ( lamp.IsValid() )
		{
			lamp.WorldPosition = from - hit.Direction * 4 + Vector3.Up * 3;
			lamp.LightColor = Color.Lerp( new Color( 0.424f, 0.957f, 0.447f ), new Color( 0.863f, 0.906f, 0.125f ), 0.5f + 0.5f * MathF.Sin( Time.Now * 13 ) ) * 3.5f * shakes;
		}
		// What it burns is one line only for as long as it goes along something
		var lies = to + (hit.Hit ? hit.Normal * 2 : Vector3.Zero);
		if ( !hit.Hit || end.WorldPosition.Distance( lies ) > 30 )
		{
			trail?.Stop();
			trail = null;
		}
		end.WorldPosition = lies;
		end.WorldRotation = Rotation.LookAt( hit.Hit ? hit.Normal : -hit.Direction );
		if ( hit.Hit && !trail.IsValid() )
			trail = EffectPlayer.At( Scene, end.WorldTransform.WithRotation( Rotation.Identity ), end, 0, 1, Laser + "EndOfBeamGlow_00" );
		// Whoever is in it lights up
		if ( nextGlow && hit.Hit && hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<BaseNpc>() is not null )
		{
			nextGlow = 0.5f;
			EffectPlayer.At( Scene, end.WorldTransform, end, 0.6f, 1, Laser + "Impact.HitEffect_00" );
		}
	}

	/// <summary>Whoever it has killed goes up in a burst of light.</summary>
	void Finish()
	{
		if ( IsProxy || victim is null )
			return;
		if ( victim.IsValid() && victim.Health > 0 )
		{
			if ( TimeSinceShoot > 0.5f )
				victim = null;
			return;
		}
		if ( TimeSinceShoot < 0.6f )
			Burst( victimAt );
		victim = null;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Burst( Vector3 at )
	{
		if ( Application.IsDedicatedServer )
			return;
		EffectPlayer.Burst( Scene, at, Vector3.Up, Laser + "Impact.Laser_Impact_Med" );
		TyphonSpot.Leave( Scene, at, new[] { "Play_Explosion_QBeam_Burst_1" } );
	}

	protected override void OnHolstered()
	{
		if ( !IsProxy )
			Beam = 0;
		PutOut();
		glow?.Stop();
		shine?.Stop();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		PutOut();
		glow?.Stop();
		shine?.Stop();
		(glow, shine) = (null, null);
		base.OnDisabled();
	}

	protected override void OnEquipped()
	{
		if ( !IsProxy )
			Beam = 0;
		base.OnEquipped();
	}
}

/// <summary>The GLOO Cannon, whose foam sticks to walls, floors and whoever it hits, and gets hard.</summary>
[Title( "Prey GLOO Cannon" ), Category( "Prey" ), Icon( "bubble_chart" ), Hide]
public sealed class PreyFoamGun : PreyWeapon
{
	[Sync, Change( nameof( OnSpraying ) )] public bool Spraying { get; private set; }
	TimeSince pressed;

	protected override void Think()
	{
		if ( Input.Down( "attack1" ) && !IsReloading && HasPrimaryAmmo() && TimeSinceEquipped() )
			pressed = 0;
		bool on = pressed < 0.12f;
		if ( Spraying != on )
			Spraying = on;
	}

	bool TimeSinceEquipped() => NextPrimaryFire <= Kind.Delay + 0.01f;

	void OnSpraying( bool before, bool after )
	{
		if ( after )
		{
			Show( "fire", loop: true );
			Hear( "Play_WPN_AmberGun_Fire" );
		}
		else
		{
			Show( "fire_out" );
			Hear( "Stop_WPN_AmberGun_Fire" );
		}
	}

	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() )
			return;
		var ray = AimRay;
		ray.Forward = ray.Forward.WithAimCone( 1.2f );
		var hit = BulletTrace( ray, Ballistics.Range, 2 ).Run();
		TimeSinceShoot = 0;
		ShootEffects( new ShotEffect( hit.EndPosition, false, Vector3.Zero, null, null ) );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		// Everybody sees to the flight of it, and the host to what comes of it
		GlooBlob.Launch( Scene, MuzzleSeen.Position, shot.HitPosition, (Holder?.GameObject ?? GameObject).Root );
		if ( !Application.IsDedicatedServer )
			Flash( Kind.Flash, 0.3f );
	}

	protected override void OnEquipped()
	{
		if ( !IsProxy )
			Spraying = false;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		if ( !IsProxy )
			Spraying = false;
		base.OnHolstered();
	}
}

/// <summary>The Huntress Boltcaster. A toy: its darts do no harm, but a Mimic can't keep still when it's hit by one.</summary>
[Title( "Prey Boltcaster" ), Category( "Prey" ), Icon( "toys" ), Hide]
public sealed class PreyDartGun : PreyWeapon
{
	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() )
			return;
		TimeSinceShoot = 0;
		var ray = HandRay;
		ShootEffects( new ShotEffect( ray.Position + ray.Forward * 500, false, Vector3.Zero, null, null ) );
		Launch( ray.Position + ray.Forward * 18, ray.Forward );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 from, Vector3 along )
	{
		// It isn't fired from anywhere but where they are
		if ( from.Distance( WorldPosition ) > 200 )
			return;
		PreyDart.Fire( Scene, from, along.Normal, Attacker );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !Application.IsDedicatedServer )
			Show( "fire", 0.03f );
	}
}

/// <summary>The wrench, or one for each hand. Swings go from side to side, and one that's been wound up hits harder.</summary>
[Title( "Prey Wrench" ), Category( "Prey" ), Icon( "build" ), Hide]
public sealed class PreyWrench : PreyWeapon
{
	/// <summary>How long after it begins a swing lands, and how long winding up takes.</summary>
	const float Lands = 0.13f, WindsUp = 0.35f;

	[Sync, Change( nameof( OnWinding ) )] public bool Winding { get; private set; }
	TimeSince wound, lastSwing;
	int side;
	bool heavy;
	float landsAt;

	int Swings => Kind.Both ? 7 : 2;

	protected override bool WantsPrimaryAttack() => false;
	protected override bool WantsSecondaryAttack() => false;
	protected override bool WantsReload() => false;

	protected override void Think()
	{
		if ( landsAt > 0 && Time.Now >= landsAt )
		{
			landsAt = 0;
			Land();
		}
		if ( Winding )
		{
			if ( Input.Down( "attack2" ) )
				return;
			Winding = false;
			heavy = wound > WindsUp;
			Swing();
			return;
		}
		if ( NextPrimaryFire > 0 )
			return;
		if ( Input.Pressed( "attack2" ) && Kind.Find( "in_0" ) is not null )
		{
			wound = 0;
			Turn();
			Winding = true;
		}
		else if ( Input.Down( "attack1" ) )
		{
			heavy = false;
			Turn();
			Swing();
		}
	}

	/// <summary>The other way around than the last, unless that was a while ago.</summary>
	void Turn()
	{
		side = lastSwing > 1.6f ? 0 : (side + 1) % Swings;
		lastSwing = 0;
	}

	void Swing()
	{
		lastSwing = 0;
		landsAt = Time.Now + Lands;
		SetNextPrimaryFire( Kind.Delay * (heavy ? 1.5f : 1) );
		var ray = AimRay;
		ShootEffects( new ShotEffect( ray.Position + ray.Forward * Ballistics.Range, false, heavy ? Vector3.Up : Vector3.Zero, null, null ) );
	}

	/// <summary>By something it's been built into, with nobody to see the swing through.</summary>
	public override void PrimaryAttack()
	{
		Swing();
		if ( IsHeld )
			return;
		landsAt = 0;
		Land();
	}

	protected override void OnEquipped()
	{
		landsAt = 0;
		if ( !IsProxy )
			Winding = false;
		base.OnEquipped();
	}

	void OnWinding( bool before, bool after )
	{
		if ( after )
		{
			Show( $"in_{side}" );
			ShowThen( $"hold_{side}", LengthOf( $"in_{side}" ), true );
			Hear( "Play_Player_Wrench_Charge_LP" );
		}
		else
			Hear( "Stop_Player_Wrench_Charge_LP" );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( Application.IsDedicatedServer )
			return;
		// Others only know how hard it was from this
		bool heavy = shot.Normal != Vector3.Zero;
		Show( heavy && Kind.Find( $"out_{side}" ) is not null ? $"out_{side}" : $"swing_{side}", 0.05f );
		Hear( heavy ? "Play_Player_Wrench_Charged_Attack" : "Play_Wrench_Melee" );
	}

	void Land()
	{
		var ray = HandRay;
		var trace = BulletTrace( ray, Ballistics.Range, 0 );
		var hit = trace.Run();
		if ( !hit.Hit )
			hit = trace.Radius( 9 ).Run();
		if ( !hit.Hit || !hit.GameObject.IsValid() )
			return;
		ShootBullet( hit, Ballistics.Damage * (heavy ? 2.2f : 1), Ballistics.Force * (heavy ? 2 : 1), new TagSet { "melee" } );
		bool alive = hit.GameObject.GetComponentInParent<BaseNpc>() is not null || hit.GameObject.GetComponentInParent<PlayerController>() is not null;
		var able = Kind.Moves.Where( x => x.Name.StartsWith( $"{(alive ? "struck" : "hit")}_{side}_" ) ).ToArray();
		if ( able.Length > 0 )
			Show( Game.Random.FromArray( able ).Name, 0.04f );
		Mark( hit.HitPosition, hit.Normal, hit.GameObject, hit.Surface );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Mark( Vector3 at, Vector3 normal, GameObject on, Surface surface )
	{
		if ( Application.IsDedicatedServer )
			return;
		ImpactPrefab( on, surface, at, normal );
		TyphonSpot.Leave( Scene, at, new[] { "Play_Impact_Wrench" } );
		if ( (surface?.SoundCollection.ImpactHard ?? surface?.GetBaseSurface()?.SoundCollection.ImpactHard) is { } thud )
			Sound.Play( thud, at );
	}

	protected override void OnHolstered()
	{
		landsAt = 0;
		if ( !IsProxy )
			Winding = false;
		base.OnHolstered();
	}
}

/// <summary>Something to throw, or to put down, that goes off a moment later. There's always another one.</summary>
[Title( "Prey Grenade" ), Category( "Prey" ), Icon( "brightness_low" ), Hide]
public sealed class PreyGrenade : PreyWeapon
{
	enum Stage { Ready, Raised, Gone }
	Stage stage;
	TimeSince raised;
	float leavesAt;
	bool gently;

	protected override bool WantsPrimaryAttack() => false;
	protected override bool WantsSecondaryAttack() => false;
	protected override bool WantsReload() => false;

	protected override void Think()
	{
		if ( leavesAt > 0 && Time.Now >= leavesAt )
		{
			leavesAt = 0;
			var ray = HandRay;
			var out2 = Scene.Trace.Ray( ray.Position, ray.Position + ray.Forward * 26 ).Radius( 5 ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger" ).Run();
			Let( out2.EndPosition, gently ? ray.Forward * 90 : ray.Forward * 760 + Vector3.Up * 120 );
		}
		if ( stage == Stage.Gone )
		{
			if ( NextPrimaryFire > 0 )
				return;
			stage = Stage.Ready;
			Hands?.Play( "select", 0 );
			SetNextPrimaryFire( LengthOf( "select" ) * 0.7f );
		}
		else if ( stage == Stage.Ready && NextPrimaryFire <= 0 )
		{
			if ( Input.Pressed( "attack1" ) )
			{
				stage = Stage.Raised;
				raised = 0;
				Act( "throw_in", false );
			}
			else if ( Input.Pressed( "attack2" ) )
				Leave( true );
		}
		else if ( stage == Stage.Raised && !Input.Down( "attack1" ) && raised > 0.25f )
			Leave( false );
	}

	void Leave( bool gently )
	{
		this.gently = gently;
		stage = Stage.Gone;
		leavesAt = Time.Now + (gently ? WeaponKind.Placed : WeaponKind.Thrown);
		var move = gently ? "deploy" : "throw";
		Act( move, true );
		SetNextPrimaryFire( LengthOf( move, 1 ) );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Act( string move, bool gone )
	{
		if ( gone )
			PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer )
			return;
		Show( move );
		if ( !gone )
			ShowThen( "throw_idle", LengthOf( "throw_in" ), true );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Let( Vector3 from, Vector3 velocity )
	{
		if ( from.Distance( WorldPosition ) > 200 )
			return;
		PreyCharge.Throw( Scene, Kind, from, velocity.ClampLength( 1200 ), Attacker );
	}

	public override void PrimaryAttack()
	{
		var ray = AimRay;
		PreyCharge.Throw( Scene, Kind, ray.Position + ray.Forward * 20, ray.Forward * 760, Attacker );
	}

	protected override void OnHolstered()
	{
		(stage, leavesAt) = (Stage.Ready, 0);
		base.OnHolstered();
	}
}
