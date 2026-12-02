namespace GoldSrc.Nexon;

public sealed class RushingZombie : StudioZombie
{
	bool Runner => Data.AnimationType == 2;
	string RushClip => Runner ? "attack_run" : "attack_move";
	float MoveDuration => Runner ? 0.90f : 1.87f;

	internal override IEnumerable<StudioSequence> ExtraSequences => base.ExtraSequences.Append( Find( RushClip ) );

	internal override bool TryMovingAttack( GameObject target, Vector3 aim )
	{
		var range = Runner ? 60f : 80f;
		if ( WorldPosition.DistanceSquared( target.WorldPosition ) > range * range || !CanHit( target, aim ) ) return false;
		if ( Find( RushClip ) is not { } clip ) return false;

		// Commit to the target's direction at the start of the rush.
		var direction = (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		var speed = Runner ? 100f : 50f;
		if ( !MoveToward( WorldPosition + direction * speed * MoveDuration, 0, speed / Definition.Speed ) ) return false;
		AttackWith( target, clip, cooldown: Runner ? 1.3f : 1.9f );
		return true;
	}

	internal override float[] StrikeTimes( StudioSequence attack ) => attack.Name == RushClip
		? [Runner ? 0.33f : 0.90f] : base.StrikeTimes( attack );

	internal override void FinishAction( string name )
	{
		if ( name == RushClip ) Movement?.Stop();
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && Action is not null && Action == RushClip && ActionTime >= MoveDuration && Movement?.MoveTarget is not null )
			Movement.Stop();
		base.OnUpdate();
	}
}
