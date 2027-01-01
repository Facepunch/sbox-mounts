namespace IWEngine.WorldAtWar;

// Those who see a Monkey Bomb dance don't care for anything else
public sealed partial class WarZombie
{
	/// <summary>How close they gather around it, and from how far they groan at it.</summary>
	const float LureRing = 45, GroanRange = 500;

	TimeUntil _nextGroan;

	/// <returns>Whether there is one.</returns>
	bool FollowLure()
	{
		if ( IsHound || Grenade.LureFor( Scene, WorldPosition ) is not { } lure ) return false;
		if ( ActiveSchedule is not null ) EndCurrentSchedule();
		_victim = null;
		var way = (WorldPosition - lure.WorldPosition).WithZ( 0 );
		if ( way.Length < GroanRange && _nextGroan )
		{
			_nextGroan = Game.Random.Float( 2, 3 );
			Groan();
		}
		if ( way.Length <= LureRing )
		{
			Movement.Stop();
			TurnTo( lure.GameObject );
			return true;
		}
		if ( !_nextPath ) return true;
		_nextPath = PathStep;
		var goal = lure.WorldPosition + way.Normal * LureRing * 0.7f;
		Movement.MoveTo( Movement.ProjectPoint( goal ) ?? goal, LureRing * 0.3f, _gait?.Speed ?? 0 );
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Groan() => Say( "zombie_groan_monkey" );
}
