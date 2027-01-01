namespace IWEngine.CallOfDuty;

// Soldiers behind the machine guns of a map, on the host
public sealed partial class EnemySoldier
{
	const float PostFar = 1100, PostClose = 70, TooClose = 170, TurnAway = 0.8f;

	Vehicle _post;
	TimeUntil _nextPost = Game.Random.Float( 4, 15 ), _nextBurst = 0, _burstEnds = 0;
	/// <summary>How long the enemy has been where the gun can't get to.</summary>
	TimeSince _sinceInReach = 0;

	/// <summary>The machine gun that he is behind, or null.</summary>
	Vehicle Manned => IsSeated && Vehicle.SeatOf( GameObject )?.Vehicle is { Kind.IsMounted: true } gun ? gun : null;

	bool CanMan( Vehicle gun ) => gun.IsValid() && gun.Kind is { IsMounted: true } && gun.Seats.FirstOrDefault() is { IsValid: true, IsOccupied: false } && gun.IsOpenTo( GameObject );

	/// <summary>Look for a machine gun that nobody uses, and go there.</summary>
	bool TakesPost()
	{
		if ( _post.IsValid() )
		{
			if ( _nextPost || !CanMan( _post ) )
			{
				(_post, _goal, _nextPost) = (null, null, Game.Random.Float( 15, 40 ));
				return false;
			}
			var place = _post.PostAt;
			if ( WorldPosition.WithZ( 0 ).Distance( place.WithZ( 0 ) ) < PostClose && MathF.Abs( WorldPosition.z - place.z ) < PostClose )
			{
				var gun = _post;
				(_post, _goal, _nextPost) = (null, null, Game.Random.Float( 20, 45 ));
				Movement.Stop();
				if ( !EnterSeat( gun.Seats[0] ) ) return false;
				Board();
				(_leave, _sinceInReach) = (Game.Random.Float( 35, 90 ), 0);
				Stance = gun.Kind.Post.Value;
				return true;
			}
			if ( _goal is null ) SetGoal( place );
			return true;
		}
		if ( !_nextPost || !Match.IsRunning ) return false;
		_nextPost = Game.Random.Float( 5, 12 );
		if ( Game.Random.Float() < 0.45f ) return false;
		_post = Scene.GetAllComponents<Vehicle>().Where( x => CanMan( x ) && x.PostAt.Distance( WorldPosition ) < PostFar ).OrderBy( x => x.PostAt.Distance( WorldPosition ) ).FirstOrDefault();
		if ( !_post.IsValid() ) return false;
		_nextPost = 18;
		_goal = null;
		return true;
	}

	/// <summary>Watch over what's in front of the gun, and shoot in bursts.</summary>
	void Man( Vehicle gun, VehicleSeat seat )
	{
		Eyes = gun.BarrelAngles;
		LookAround();
		_velocity = Vector3.Zero;
		bool knows = _enemy.IsValid() && (_sees || _sinceSeen < 3);
		var at = knows ? _sees ? ChestOf( _enemy ) : _seenAt + Vector3.Up * 40 : Vector3.Zero;
		if ( !knows || gun.CanPointAt( at ) && at.Distance( gun.WorldPosition ) > TooClose ) _sinceInReach = 0;
		// Someone came around the side, or he has seen nobody for a long time
		if ( _sinceInReach > TurnAway || _leave && !_sees )
		{
			Stance = Stance.Standing;
			GetOut( seat );
			_nextPost = Game.Random.Float( 20, 45 );
			return;
		}
		if ( !knows )
		{
			float sweep = MathF.Sin( Time.Now * 0.5f + Id.GetHashCode() % 7 ) * 25;
			gun.Take( seat.Number, default, gun.WorldPosition + Rotation.FromYaw( gun.WorldRotation.Yaw() + sweep ).Forward * 2000, false, false );
			return;
		}
		if ( _nextWobble )
		{
			_nextWobble = 0.4f;
			_wobble = Vector3.Random * new Vector3( 1, 1, 0.5f );
		}
		if ( _nextBurst )
		{
			_burstEnds = Game.Random.Float( 0.3f, 0.9f );
			_nextBurst = _burstEnds + Game.Random.Float( 0.4f, 1.1f );
		}
		var aim = at + _wobble * ErrorAt( at.Distance( gun.WorldPosition ) );
		gun.Take( seat.Number, default, aim, _sees && !_burstEnds && _sinceFound > Reaction && gun.IsOnTarget( SeatKind.Gunner, aim, 4 ), false );
	}
}
