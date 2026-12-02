using DamageEvent = Sandbox.Component.IDamageable.DamageEvent;

namespace Source1.Hl2;

public sealed class Hunter : CreatureNpc
{
	private protected override void MeleeSound( bool hit )
	{
		if ( !hit ) return;
		PlayCreatureSound( "NPC_Hunter.MeleeHit" );
		PlayCreatureSound( "NPC_Hunter.TackleHit" );
	}

	TimeUntil _nextHeavy, _nextGesture, _gestureEnd;
	string _gestureActivity;

	private protected override bool IsFullFlinch( string activity ) => activity == "ACT_HUNTER_STAGGER" || base.IsFullFlinch( activity );
	private protected override bool IsFlinchGesture( string activity ) => activity is "ACT_HUNTER_FLINCH_N" or "ACT_HUNTER_FLINCH_S" or "ACT_HUNTER_FLINCH_E" or "ACT_HUNTER_FLINCH_W";

	private protected override bool IsHeavyDamage( DamageEvent hit )
	{
		if ( hit.AcceptedDamage < 45 || (hit.AcceptedDamage < 180 && _nextHeavy > 0) ) return false;
		_nextHeavy = Game.Random.Float( 15, 25 );
		return true;
	}

	protected override void OnDamaging( DamageEvent hit )
	{
		base.OnDamaging( hit );
		var info = hit.DamageInfo;
		if ( (info.Tags.Has( DamageTags.Crush ) || info.Tags.Has( "impact" )) && !info.Tags.Has( "vehicle" )
			&& info.Weapon?.GetComponentInParent<PhyscannonThrow>()?.RecentlyThrown != true )
			hit.Cancelled = true;
		if ( info.Weapon?.GetComponent<HunterFlechette>() is not null )
			hit.Cancelled = true;
	}

	private protected override void ReactToHit( DamageEvent hit )
	{
		var info = hit.DamageInfo;
		if ( info.Tags.Has( DamageTags.Crush ) || info.Tags.Has( "impact" ) || info.Tags.Has( DamageTags.Explosion ) || info.Tags.Has( "blast" ) )
		{
			if ( PlayFullFlinch( "ACT_HUNTER_STAGGER", 0 ) ) GetComponent<Charge>()?.Interrupt();
			return;
		}

		if ( _nextGesture > 0 )
			_nextGesture = Game.Random.Float( 0, 0.3f );
		else
		{
			var direction = (info.Position - info.Origin).Normal;
			var forward = WorldRotation.Forward;
			var dot = forward.Dot( direction );
			var activity = dot > 0.707f ? "ACT_HUNTER_FLINCH_N" : dot < -0.707f ? "ACT_HUNTER_FLINCH_S"
				: forward.Cross( direction ).z > 0 ? "ACT_HUNTER_FLINCH_W" : "ACT_HUNTER_FLINCH_E";
			if ( activity != _gestureActivity || _gestureEnd <= 0 )
			{
				var duration = PlayFlinchGesture( activity );
				if ( duration > 0 )
				{
					_gestureActivity = activity;
					_gestureEnd = duration;
					_nextGesture = Game.Random.Float( 0.3f, 1 );
				}
			}
		}
		base.ReactToHit( hit );
	}
}
