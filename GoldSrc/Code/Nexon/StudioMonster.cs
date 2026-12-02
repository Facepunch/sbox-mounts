namespace GoldSrc.Nexon;

public class StudioMonster : Actor
{
	float _damageSinceFlinch;
	internal virtual string SpawnAction => null;

	internal override void IdleMovement()
	{
		if ( Data.BehaviorTree is null )
		{
			base.IdleMovement();
			return;
		}
		if ( !Movement.IsValid() || Definition.Speed <= 0 || NextWander > 0 ) return;
		NextWander = 15;
		// Studio roaming picks a cell within three 40-unit blocks on either axis.
		var offset = new Vector3( Game.Random.Int( -3, 3 ), Game.Random.Int( -3, 3 ), 0 ) * 40;
		var speed = Data.BehaviorTree is "ChinaMonster" or "A101AR" or "A104RL" ? 40 : 20;
		MoveToward( WorldPosition + offset, 10, speed / Definition.Speed );
	}

	internal override StudioSequence ChooseDeathSequence( ITagSet groups, Vector3 direction )
	{
		var tree = Data.BehaviorTree;
		if ( tree is not ("Minion" or "HooliganMelee" or "HooliganThrow" or "ChinaMonster" or "Snowman") )
			return base.ChooseDeathSequence( groups, direction );

		var gait = Action ?? MovementSequence( Animation.MoveVelocity.Length )?.Name;
		if ( gait is "run" or "run2" ) return Find( tree == "Minion" ? "back" : "forward" );
		if ( IsHeadHit( groups ) ) return Find( "head" );
		if ( groups.Has( "hitgroup_2" ) || groups.Has( "hitgroup_3" ) ) return Find( "gutshot" );
		if ( groups.Has( "hitgroup_4" ) ) return Find( "left" );
		if ( groups.Has( "hitgroup_5" ) ) return Find( "right" );

		var sidedLegs = tree is "Minion" or "HooliganMelee";
		if ( groups.Has( "hitgroup_6" ) ) return Find( sidedLegs ? "left" : "back" );
		if ( groups.Has( "hitgroup_7" ) ) return Find( sidedLegs ? "right" : "back" );
		return Find( tree switch
		{
			"Minion" or "HooliganMelee" => "gutshot",
			"HooliganThrow" => Game.Random.Int( 0, 1 ) == 0 ? "death1" : "death2",
			_ => "death2"
		} );
	}

	internal override StudioSequence SelectFlinch( IDamageable.DamageEvent damage )
	{
		if ( Data.BehaviorTree is null ) return base.SelectFlinch( damage );
		if ( damage.AcceptedDamage <= 0 || damage.Instigator?.GetComponentInParent<PlayerController>() is null ) return null;

		// Studio accumulates player damage across hits and discards the excess after a flinch.
		_damageSinceFlinch += damage.AcceptedDamage;
		if ( _damageSinceFlinch <= 80 ) return null;
		_damageSinceFlinch = 0;
		return HitReaction( damage.DamageInfo );
	}

	internal virtual StudioSequence HitReaction( DamageInfo hit )
	{
		var head = HitStudioModel( hit ) && IsHeadHit( HitGroups( hit ) );
		return Data.BehaviorTree switch
		{
			"Mushroom" => Find( "damage" ),
			"HooliganMelee" => Find( Game.Random.Int( 0, 1 ) == 0 ? "gut_flinch1" : "gut_flinch2" ),
			"ChinaMonster" => Find( head ? "head_flinch" : "gut_flinch2" ),
			"HooliganThrow" or "A101AR" or "A104RL" => Find( head ? "head_flinch" : "gut_flinch1" ),
			"Snowman" => Find( head ? "head_flinch" : "gut_flinch" ),
			"Minion" => Find( (Action ?? MovementSequence( Animation.MoveVelocity.Length )?.Name) switch
			{
				"run" => "Flinch_run", "walk" => "Flinch_walk", _ => "Flinch_idle"
			} ),
			_ => null
		};
	}

	internal override void PlaceAtSpawn()
	{
		base.PlaceAtSpawn();
		if ( SpawnAction is { } name && Find( name ) is { } sequence ) PlayAction( sequence );
	}

	internal override void ModifyDamage( IDamageable.DamageEvent hit )
	{
		base.ModifyDamage( hit );
		var groups = HitGroups( hit.DamageInfo );
		if ( groups.Has( "hitgroup_2" ) || groups.Has( "hitgroup_3" ) ) hit.AcceptedDamage *= 1.5f;
		else if ( groups.Has( "hitgroup_6" ) || groups.Has( "hitgroup_7" ) ) hit.AcceptedDamage *= 0.75f;
	}
}
