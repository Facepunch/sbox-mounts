using GoldSrc.HalfLife;

namespace GoldSrc.Ricochet;

[Hide]
public abstract class DiscPlayer : PlayerNpc
{
	internal override string HeldModel => "p_disc";
	internal override float? AttackInterval => 0.5f;
	internal override NpcSounds Sounds { get; } = new( Attack: "weapons/cbar_miss1.wav", Death: "scream" );

	internal override void ConfigureSequences( ref StudioSequence idle, ref StudioSequence walk, ref StudioSequence run, ref StudioSequence attack )
	{
		walk = Find( "base_walk" );
		run = Find( "base_run" );
	}

	internal override void FireProjectile( GameObject target, Vector3 origin, Vector3 direction ) =>
		NpcProjectile.Fire<Disc>( this, target, HullCenter, direction.WithZ( 0 ).Normal, Disc.Speed );
}

[Title( "Male Disc Player" ), Category( "Ricochet" )]
[NpcDefinition( "ricochet_male", "player/male/male", MonsterClass.HumanMilitary, 100, 16, 72, 320,
	Mount = "ricochet", Attack = NpcAttack.Projectile, IdleSequence = "base_stand", AttackSequence = "base_stand_throw", ProjectileModel = "disc", Range = 2048 )]
public sealed class Male : DiscPlayer;

[Title( "Female Disc Player" ), Category( "Ricochet" )]
[NpcDefinition( "ricochet_female", "player/female/female", MonsterClass.HumanMilitary, 100, 16, 72, 320,
	Mount = "ricochet", Attack = NpcAttack.Projectile, IdleSequence = "base_stand", AttackSequence = "base_stand_throw", ProjectileModel = "disc", Range = 2048 )]
public sealed class Female : DiscPlayer;
