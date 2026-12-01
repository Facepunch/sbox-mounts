namespace GoldSrc.Nexon;

public sealed class ScenarioZombie : StudioMonster
{
	const string WalkAttack = "zbs_attack_walk", Run1 = "zbs_attack1_run", Run2 = "zbs_attack2_run";

	internal override string[] ExtraActions => [Run1, Run2];

	float _standaloneReach;

	internal override void ConfigureSequences( ref StudioSequence idle, ref StudioSequence walk, ref StudioSequence run, ref StudioSequence attack )
	{
		base.ConfigureSequences( ref idle, ref walk, ref run, ref attack );
		// Some encounter attacks specify a reach inside the NPC's own hull. Use the swing's forward extent in sandbox.
		_standaloneReach = Definition.Range > 0 && Definition.Range < Definition.Radius ? attack?.Description.Max.x ?? 0 : 0;
	}

	internal override bool WithinReach( GameObject target, Vector3 aim, float range )
	{
		if ( Find( WalkAttack ) is null ) return base.WithinReach( target, aim, System.MathF.Max( range, _standaloneReach ) );

		var bounds = TargetHullBounds( target );
		var offset = (bounds.Center - WorldPosition).WithZ( 0 );
		if ( offset.LengthSquared > AttackRange * AttackRange || WorldRotation.Forward.WithZ( 0 ).Normal.Dot( offset.Normal ) <= 0.8f ) return false;

		// The horizontal swing can reach a hull up to five units above or below the zombie.
		var own = TargetHullBounds( GameObject );
		return bounds.Maxs.z > own.Mins.z - 5 && bounds.Mins.z < own.Maxs.z + 5;
	}

	internal override void BeginAttack( GameObject target )
	{
		if ( Find( WalkAttack ) is not { } attack )
		{
			base.BeginAttack( target );
			return;
		}

		if ( Animation.MoveVelocity.WithZ( 0 ).LengthSquared > 20 * 20 )
			attack = Find( Game.Random.Int( 0, 1 ) == 0 ? Run1 : Run2 ) ?? attack;

		AttackWith( target, attack );
		AdvanceAction(); // The hit lands when the zombie starts the swing.
	}

	internal override float[] StrikeTimes( StudioSequence attack ) => attack.Name is WalkAttack or Run1 or Run2 ? [0] : base.StrikeTimes( attack );
}
