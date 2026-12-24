namespace BlackOps2;

// Those who see a Monkey Bomb dance don't care for anything else
public sealed partial class Zombie
{
	/// <summary>How close they gather around it.</summary>
	const float LureRing = 42;

	/// <returns>Whether there is one.</returns>
	bool FollowLure()
	{
		if ( !IsOrdinary || ((Component)Grenade.LureFor( Scene, WorldPosition ) ?? GunProjectile.LureFor( Scene, WorldPosition )) is not { } lure ) return false;
		if ( ActiveSchedule is not null ) EndCurrentSchedule();
		var way = (WorldPosition - lure.WorldPosition).WithZ( 0 );
		if ( way.Length <= LureRing )
		{
			Movement.Stop();
			TurnTo( lure.GameObject );
			return true;
		}
		if ( !_nextPath ) return true;
		_nextPath = 0.2f;
		var goal = lure.WorldPosition + way.Normal * LureRing * 0.7f;
		bool leads = FindWay( goal, lure.GameObject );
		if ( (_ahead.IsValid() || _step == WindowStep.Go) && GoToWindow() ) return true;
		if ( leads && _aim >= 0 )
		{
			TakeWay();
			return true;
		}
		Movement.MoveTo( Movement.ProjectPoint( goal ) ?? goal, LureRing * 0.3f, Stride );
		return true;
	}
}
