using Sandbox;
using Sandbox.Npcs;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public Dictionary<string, float> RegionDamage { get; set; }
	[Property] public float BurnDamageScale { get; set; } = 1;
	// A listener can cancel a hit or deal another hit before OnDamaged commits the armor cost.
	sealed record ArmorHit( float Absorbed );
	ConditionalWeakTable<IDamageable.DamageEvent, ArmorHit> armorHits;

	[Property, Alias( "Armor" ), Sync( SyncFlags.FromHost )] public float Armour { get; set; }
	[Property] public float MaxArmour { get; set; }
	[Property] public bool TakesHitsWithoutDamage { get; set; }
	[Property] public bool RegionalBulletDamage { get; set; }
	[Property] public float BulletDamageMultiplier { get; set; } = 1;
	[Property] public float RifleHeadHeight { get; set; }
	[Property] public float RifleHeadScale { get; set; }
	[Property] public ModelRenderer ShotgunHead { get; set; }
	[Property] public float HeadHitOffset { get; set; }
	[Property] public float PistolHeadScale { get; set; }
	[Property] public float ShotgunHeadScale { get; set; }

	[Property] public string[] ImpactTypes { get; set; }
	[Property] public float SameImpactScale { get; set; } = 1;

	internal void ApplyAnimalImpact( GameObject victim, IDamageable target, Vector3 origin, Vector3 point, Vector3 impulse, float? damageAmount = null )
	{
		var npc = victim.GetComponent<BaseNpc>();
		float amount = damageAmount ?? (npc.IsValid() && npc is not MountedPawn { ResistsCharge: true } ? npc.Health : 50);
		// Damage classes inherit in Unreal. The original elephant ignores the whole smash family.
		if ( npc is MountedPawn { ImpactTypes.Length: > 0 } other && other.SameImpactScale != 1
			&& ImpactTypes is not null && System.Array.IndexOf( ImpactTypes, other.ImpactTypes[0] ) >= 0 )
		{
			if ( other.SameImpactScale == 0 ) return;
			amount = (int)(amount * other.SameImpactScale);
		}
		var damage = new DamageInfo( amount, GameObject, GameObject ) { Origin = origin, Position = point, Impulse = impulse };
		damage.Tags.Add( ImpactTypes is not null && System.Array.IndexOf( ImpactTypes, "BaseFX/SmashDamage" ) >= 0 ? "smash" : "blunt" );
		target?.OnDamage( damage );
		if ( victim.IsValid() && (npc is null || npc.IsValid() && npc.Health > 0) && victim.GetComponent<Rigidbody>() is { IsProxy: false } body )
			body.ApplyImpulse( impulse );
	}

	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		var info = hit.DamageInfo;
		if ( Complains && hit.AcceptedDamage > 0 ) Vocalize( HurtSounds );
		if ( Immune || (Burning.IsValid() && info.Tags.Has( "burn" ) && (TakesHitsWithoutDamage || info.Weapon != Burning.GameObject)) || ShieldHit( info ) || BlocksSwing( info )
			|| (ShockThreshold == 0 && info.Tags.Has( "shock" )) || (AnthraxScale <= 0 && info.Tags.Has( "anthrax" )) )
		{
			hit.Cancelled = true;
			return;
		}

		if ( CowHead.Model is not null && !CowHeadLost && CowHead.Breaks( info, WorldRotation.Forward, CollisionCenter, cowHeadDamage, out var crush )
			&& (crush || !CowHead.Undead) )
		{
			hit.AcceptedDamage = Health;
			return;
		}
		if ( TakesHitsWithoutDamage )
		{
			hit.AcceptedDamage = 0;
			return;
		}

		if ( SurvivesDismemberment && hit.AcceptedDamage > 0 && info.Tags.HasAny( "explosion", "smash" ) )
		{
			if ( Networking.IsHost && Limbs.Bones is { Length: > 0 } )
			{
				var cut = Game.Random.Int( 0, 6 );
				if ( cut < 4 ) SeverLimb( cut, !info.Tags.Has( "explosion" ) );
				else if ( cut == 4 && !MissingPelvis ) SplitLivingZombie( info );
				else if ( cut == 5 ) TrySeverHead( info );
			}
			hit.AcceptedDamage = ZombieSeverDamage();
			return;
		}

		bool zombieSmash = info.Tags.Has( "zombie_smash" );
		if ( hit.AcceptedDamage > 0 && (zombieSmash || info.Tags.Has( "sledge" )) )
		{
			var incoming = hit.AcceptedDamage;
			hit.AcceptedDamage = (int)(incoming * (zombieSmash ? ZombieSmashScale : SledgeScale));
			if ( Networking.IsHost && !HeadSevered && SeverableHead.IsValid() && (hit.AcceptedDamage >= incoming || (!Zombie && hit.AcceptedDamage > Health))
				&& (zombieSmash || ((MissingLimbs & 12) != 0 && info.Tags.Has( "flying_sledge" )) || info.Position.z > CollisionCenter.z) )
			{
				HeadSevered = true;
				BurstHead( HeadBurst, info.Position );
				if ( BloodEffect is not null ) PawnBlood.BurstDrips( BloodEffect, GameObject, CollisionCenter, info.Impulse ?? Vector3.Zero, Game.Random.Int( 0, 3 ) );
				hit.AcceptedDamage = Health;
				return;
			}
		}

		bool shellCut = false;
		if ( InDoubleShellRange( info ) && WorldTransform.PointToLocal( info.Position ).z < RifleHeadHeight )
		{
			if ( ShotgunHeadScale <= 0.5f && info.Weapon?.GetComponent<Weapons.SawnOff>() is { } gun )
				hit.AcceptedDamage *= gun.StandardPelletDamage / gun.Ballistics.Damage;
			shellCut = Limbs.Bones is { Length: > 0 } && (SurvivesDismemberment || hit.AcceptedDamage >= Health);
		}
		bool scythe = shellCut || info.Tags.Has( "scythe" );
		if ( hit.AcceptedDamage > 0 && (scythe || info.Tags.Has( "machete" )) )
		{
			var incoming = hit.AcceptedDamage;
			hit.AcceptedDamage = (int)(incoming * (scythe ? ScytheScale : MacheteScale));
			if ( Networking.IsHost && (Limbs.Bones is not null || SeverableHead.IsValid()) && (hit.AcceptedDamage >= incoming || (!Zombie && hit.AcceptedDamage > Health)) )
			{
				var region = scythe ? ScytheRegion( info ) : HitRegion( info );
				if ( region == BothLegs )
				{
					SeverLimb( 2, !shellCut );
					SeverLimb( 3, !shellCut );
				}
				else if ( region == Torso )
				{
					if ( SurvivesDismemberment )
					{
						SplitLivingZombie( info );
						hit.AcceptedDamage = ZombieSeverDamage();
						return;
					}
					waistCut = info;
					hit.AcceptedDamage = Health;
					return;
				}
				else if ( region >= 0 ) SeverLimb( region, !shellCut );
				else if ( region == -1 && TrySeverHead( info ) )
				{
					if ( SurvivesDismemberment ) hit.AcceptedDamage = ZombieSeverDamage();
					else if ( !Zombie ) hit.AcceptedDamage = Health;
					return;
				}
			}
			if ( SurvivesDismemberment )
			{
				hit.AcceptedDamage = ZombieSeverDamage();
				return;
			}
		}

		if ( RegionDamage is not null )
		{
			foreach ( var (tag, scale) in RegionDamage )
			{
				if ( !info.Tags.Has( tag ) && info.Hitbox?.Tags.Has( tag ) != true ) continue;
				hit.AcceptedDamage = (int)(hit.AcceptedDamage * scale);
				break;
			}
		}
		// Player-owned dogs take 35% damage on the original game's normal difficulty.
		var scaleTaken = BiteDamage > 0 && Hero.IsValid() && Hero.GetComponent<PlayerController>().IsValid() ? 0.35f : DamageScale;
		if ( Cat is { Whirling: true, Dervish: { } spin } ) scaleTaken = spin.DamageScale;
		if ( scaleTaken != 1 && hit.AcceptedDamage > 0 )
			hit.AcceptedDamage = System.MathF.Max( 1, (int)(hit.AcceptedDamage * scaleTaken) );
		if ( info.Tags.Has( "burn" ) )
		{
			if ( BurnDamageScale != 1 ) hit.AcceptedDamage = (int)(hit.AcceptedDamage * BurnDamageScale);
			hit.AcceptedDamage *= FireScale;
		}
		if ( HeadshotScale( info, out var headScale, out _ ) )
		{
			hit.AcceptedDamage = MaxHealth * headScale;
			return;
		}

		hit.AcceptedDamage = BulletDamageAt( info, hit.AcceptedDamage );
		var absorbed = ArmorAbsorption( info, hit.AcceptedDamage );
		if ( absorbed > 0 )
		{
			(armorHits ??= new()).Add( hit, new( absorbed ) );
			hit.AcceptedDamage = System.MathF.Max( (int)(hit.AcceptedDamage - absorbed), System.MathF.Max( 1, (int)(MaxHealth / 100) ) );
		}
	}

	// Stop shield pellets before the weapon combines damage from the rest of its volley.
	bool IDamageable.OnTraceAttack( in DamageInfo hit ) => ShieldHit( hit );

	static bool ShieldHit( DamageInfo hit ) => hit.Hitbox?.Tags.Has( "shield" ) == true || hit.Tags.Has( "shield" );

	float BulletDamageAt( DamageInfo info, float damage )
	{
		if ( !RegionalBulletDamage || damage <= 0 || !info.Tags.HasAny( "bullet", "buckshot" ) || !info.Attacker.IsValid() ) return damage;
		var shooter = info.Attacker.GetComponent<BaseNpc>();
		if ( !shooter.IsValid() && !info.Attacker.GetComponent<PlayerController>().IsValid() ) return damage;

		// Retail measures how directly the shot enters the pawn's horizontal collision cylinder.
		var direction = (info.Position - info.Attacker.WorldPosition).WithZ( 0 ).Normal;
		var radial = (info.Position - WorldPosition).WithZ( 0 ).Normal;
		var scaled = (int)(damage * (shooter is MountedPawn pawn ? pawn.BulletDamageMultiplier : 1));
		return System.MathF.Max( (int)(scaled * System.MathF.Abs( direction.Dot( radial ) )), System.MathF.Max( 1, (int)(MaxHealth / 100) ) );
	}

	bool InDoubleShellRange( DamageInfo hit )
	{
		const float range = 440 * Units.InchesPerUnit;
		return hit.Tags.Has( "double_shell" ) && hit.Attacker.IsValid()
			&& CollisionCenter.DistanceSquared( hit.Attacker.GetComponent<MountedPawn>() is { } shooter ? shooter.CollisionCenter : hit.Attacker.WorldPosition ) < range * range;
	}

	bool HeadshotScale( DamageInfo info, out float scale, out bool burst )
	{
		scale = 0;
		burst = false;
		if ( !RegionalBulletDamage || !info.Tags.HasAny( "bullet", "buckshot" ) || !info.Weapon.IsValid()
			|| !info.Attacker.IsValid() || !info.Attacker.GetComponent<PlayerController>().IsValid()
			|| RifleHeadHeight <= 0 || WorldTransform.PointToLocal( info.Position ).z <= RifleHeadHeight ) return false;

		var weapon = info.Weapon.GetComponent<Weapons.Firearm>();
		if ( weapon is Weapons.Rifle )
		{
			burst = SurvivesDismemberment || info.Tags.Has( "super_rifle" );
			scale = SurvivesDismemberment && RifleHeadScale != 0 ? ShotgunHeadScale : RifleHeadScale;
			return true;
		}

		if ( HeadSevered || !ShotgunHead.IsValid() || info.Position.z <= ShotgunHead.WorldPosition.z + HeadHitOffset ) return false;
		var direction = info.Position - info.Attacker.WorldPosition;
		float distanceSquared = direction.WithZ( 0 ).LengthSquared;
		if ( !Zombie && weapon is { PistolHeadMultiplier: > 0 } )
		{
			const float pistolRange = 140 * Units.InchesPerUnit;
			if ( distanceSquared >= pistolRange * pistolRange || (info.Impulse ?? direction).Dot( WorldRotation.Forward ) <= 0 ) return false;
			burst = weapon.PistolHeadMultiplier > 1;
			scale = burst ? System.MathF.Min( 1, PistolHeadScale * weapon.PistolHeadMultiplier ) : PistolHeadScale;
			return true;
		}

		const float range = 220 * Units.InchesPerUnit;
		if ( weapon is not { ShotgunDamage: true } || (!InDoubleShellRange( info ) && distanceSquared >= range * range) ) return false;

		burst = true;
		scale = SurvivesDismemberment && RifleHeadScale == 0 ? 0 : ShotgunHeadScale;
		return true;
	}

	float ArmorAbsorption( DamageInfo info, float damage )
	{
		if ( Armour <= 0 || damage <= 0 || info.Tags.Has( "head" ) ) return 0;
		// Cutting and kicking both inherit BludgeonDamage and match its armor rule first.
		float fraction = info.Tags.HasAny( "bullet", "buckshot" ) ? 0.85f
			: info.Tags.HasAny( "blunt", "slash", "kick" ) ? 0.5f
			: info.Tags.HasAny( "blast", "explosion" ) ? 0.45f
			: info.Tags.Has( "smash" ) ? 0.4f : 0;
		return damage * fraction;
	}
}
