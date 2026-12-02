using Sandbox.Npcs;

namespace Source1.Hl2;

public sealed class Stalker : CreatureNpc
{
	TimeUntil _nextBreath;
	TimeUntil _nextScream;

	protected override void OnStart()
	{
		base.OnStart();
		_nextBreath = Game.Random.Float( 0, 10 );
	}

	protected override void PlayAlertSound( GameObject target )
	{
		if ( Npcs.IsPlayer( target ) && _nextScream <= 0 )
		{
			PlayCreatureSound( "NPC_Stalker.Scream" );
			_nextScream = Game.Random.Float( 10, 15 );
		}
	}

	protected override GameObject SelectCombatTarget()
	{
		if ( _nextBreath <= 0 )
		{
			PlayCreatureSound( "NPC_Stalker.Ambient01" );
			_nextBreath = Game.Random.Float( 3, 8 );
		}
		return base.SelectCombatTarget();
	}

	private protected override void StrikeRangedTarget( GameObject target, Vector3 start, Vector3 end, string tag, float damage ) =>
		Damage( target, start, end, tag, damage, impulse: (end - start).Normal * DamageForce.FromDamage( damage ) );

	protected override void PlayPainSound( Component.IDamageable.DamageEvent damage )
	{
		base.PlayPainSound( damage );
		_nextBreath = 1.5f;
	}

	// A lone stalker leaves players and their allies alone.
	protected override void SetupRelationships() { }

	protected override Relationship GetFallbackRelationship( GameObject other ) =>
		other.Tags.Has( "antlion" ) || other.GetComponent<Vortigaunt>().IsValid()
			? new( Disposition.Hostile ) : base.GetFallbackRelationship( other );
}
