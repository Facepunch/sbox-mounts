namespace IWEngine.CallOfDuty;

// Binoculars, and calling for artillery with them
public sealed partial class Gun
{
	const float StrikeReach = 20000;
	/// <summary>How long to wait for the next one when there is no match that decides about it.</summary>
	const float FreeStrikeWait = 15;

	/// <summary>When the artillery is there again.</summary>
	[Sync( SyncFlags.FromHost )] internal TimeUntil StrikeReady { get; set; }
	bool _wasReady = true;

	string Voice => Match.VoiceOf( Owner );

	/// <summary>Hear when it's time.</summary>
	void TendStrikes()
	{
		if ( !IsLocal || Kind is not { Strikes: true } || StrikeReady is var ready && (bool)ready == _wasReady ) return;
		_wasReady = !_wasReady;
		if ( _wasReady ) Sounds?.PlayFlat( $"{Voice}_arty_gtg" );
	}

	void CallStrike()
	{
		if ( !Owner.IsValid() || Kind is not { Strikes: true } ) return;
		SetNextPrimaryFire( 1 );
		var aim = AimRay;
		var hit = BulletTrace( aim, StrikeReach, 0 ).Run();
		if ( !hit.Hit ) return;
		View?.Act( GunAction.AimedFire );
		CallStrike( hit.EndPosition );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void CallStrike( Vector3 at )
	{
		if ( Kind is not { Strikes: true } kind || !StrikeReady || !Owner.IsValid() ) return;
		StrikeReady = Match.NextStrike( Owner ) ?? FreeStrikeWait;
		Barrage.Begin( kind, Owner, at );
	}
}
