namespace GoldSrc.Nexon;

public class StudioZombie : StudioMonster
{
	StudioSequence[] _swings;
	[Sync( SyncFlags.FromHost )] bool Pursuing { get; set; }
	string ChaseGait => Data.AnimationType switch { 1 => "walk4", 2 => "run2", _ => "walk2" };

	internal override void OnModelLoaded( ModelLoader loader )
	{
		// The two standing melee sets each occupy three consecutive Studio sequences.
		_swings = loader.Sequences.Skip( Data.AnimationType == 1 ? 37 : 34 ).Take( 3 ).ToArray();
	}

	internal override string SpawnAction => Data.AnimationType == 1 ? "wake22" : "wake2";
	internal override IEnumerable<StudioSequence> ExtraSequences => [.. _swings, Find( SpawnAction ), Find( ChaseGait ), Find( "flinch" ), Find( "flinch2" )];

	internal override StudioSequence HitReaction( DamageInfo hit ) => Find( Game.Random.Int( 0, 1 ) == 0 ? "flinch" : "flinch2" );

	internal override StudioSequence ChooseDeathSequence( ITagSet groups, Vector3 direction )
	{
		var gait = Action ?? MovementSequence( Animation.MoveVelocity.Length )?.Name;
		if ( gait is "run" or "run1" or "run2" or "run3" )
			return Find( Game.Random.Int( 0, 1 ) == 0 ? "death_run" : "death_run2" );
		if ( IsHeadHit( groups ) ) return Find( "death_head" );
		if ( groups.Has( "hitgroup_4" ) || groups.Has( "hitgroup_5" ) ) return Find( "death2" );
		if ( groups.Has( "hitgroup_6" ) || groups.Has( "hitgroup_7" ) ) return Find( "death3" );
		return Find( "death1" );
	}

	internal override StudioSequence MovementSequence( float speed ) => speed > 1 ? Find( Pursuing ? ChaseGait : "walk" ) : null;

	internal override void Engage( GameObject target )
	{
		Pursuing = true;
		base.Engage( target );
	}

	internal override void IdleMovement()
	{
		Pursuing = false;
		base.IdleMovement();
	}

	internal override bool InAttackRange( GameObject target, Vector3 aim )
		=> WorldRotation.Forward.Dot( aim - AimOrigin ) > 0 && base.InAttackRange( target, aim );

	// Once a swing starts, only horizontal distance to the chosen target matters.
	internal override bool CanLandStrike( GameObject target, Vector3 aim )
		=> (target.WorldPosition - WorldPosition).WithZ( 0 ).LengthSquared <= AttackRange * AttackRange;

	// Standing hits have fixed delays from swing start, independent of the sound event.
	internal override float[] StrikeTimes( StudioSequence attack ) => attack.Name switch
	{
		"attack1" or "attack33" => [0.33f],
		"attack2" or "attack31" => [0.23f],
		"attack3" => [0.40f],
		"attack32" => [0.30f],
		_ => base.StrikeTimes( attack )
	};

	internal override void BeginAttack( GameObject target )
	{
		if ( _swings.Length == 0 ) base.BeginAttack( target );
		else AttackWith( target, _swings[Game.Random.Int( 0, _swings.Length - 1 )] );
	}
}
