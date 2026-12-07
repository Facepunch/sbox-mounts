using GoldSrc.HalfLife;
using Sandbox.Npcs;

namespace GoldSrc.OpposingForce;

[Title( "Penguin" ), Category( "Opposing Force" )]
[NpcDefinition( "monster_penguin", "w_penguin", MonsterClass.AlienWeapon, 2, 4, 8, 300,
	Mount = "opfor", Movement = NpcMovement.Bouncing, Damage = 10, IdleSequence = "run", Blood = BloodColor.Red )]
public sealed class Penguin : ClassicSnark
{
	private int _blastCharges = 1;

	internal override NpcSounds Sounds { get; } = new();

	protected override Relationship GetFallbackRelationship( GameObject other ) => ClassOf( other ) switch
	{
		MonsterClass.AlienMilitary => new( Disposition.Hostile ),
		MonsterClass.PlayerAlly => new( Disposition.Friendly ),
		_ => base.GetFallbackRelationship( other )
	};

	internal override bool CanBite( Component victim ) => victim is not Penguin;

	internal override void OnBite( GameObject other )
	{
		if ( !Thrower.IsValid() || other.Root != Thrower.Root ) _blastCharges++;
	}

	internal override void Detonate()
	{
		var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition + Vector3.Down * 40 )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		Blast.Detonate( GameObject, DamageAttacker, floor.Hit ? floor.EndPosition : WorldPosition, floor.Normal,
			System.Math.Min( _blastCharges * 100, 500 ), floor.Hit, normalDamage: System.Math.Min( _blastCharges * 150, 500 ) );
	}
}
