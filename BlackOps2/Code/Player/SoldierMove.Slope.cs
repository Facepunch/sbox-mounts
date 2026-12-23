namespace BlackOps2;

// Some floors are too smooth and too steep to stand on
public sealed partial class SoldierMove
{
	const float SlopeSpeed = 620, SlopeSteer = 160, SlopeAcceleration = 1.6f, SlopeFriction = 0.2f;
	/// <summary>What is flatter than this holds everyone, and how far below the feet to look.</summary>
	const float FlatEnough = 0.985f, SlopeReach = 26;
	/// <summary>Bumps don't end the ride.</summary>
	const float SlopeGrace = 0.25f;

	bool _rides;
	TimeSince _sinceSlope;
	SoundHandle _ride;

	/// <summary>Which way down goes, or null on firm ground.</summary>
	Vector3? FindSlope()
	{
		if ( !OnGround ) return null;
		var feet = Controller.WorldPosition;
		var hit = Scene.Trace.Ray( feet + Vector3.Up * SlopeReach, feet - Vector3.Up * SlopeReach ).WithTag( MapFiller.SlipTag ).Run();
		if ( !hit.Hit || hit.StartedSolid || hit.Normal.z > FlatEnough || hit.Normal.z < 0.3f ) return null;
		return hit.Normal.WithZ( 0 ).Normal;
	}

	void SlideDown( bool slides )
	{
		if ( slides ) _sinceSlope = 0;
		bool rides = slides || _rides && _sinceSlope < SlopeGrace;
		if ( rides != _rides )
		{
			_rides = rides;
			if ( !rides ) _ride?.Stop( 0.2f );
			if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is GameMount { Sounds: { } sounds } )
			{
				sounds.PlayAt( rides ? "zmb_slide_start" : "zmb_slide_end", Controller.WorldPosition );
				if ( rides ) _ride = sounds.Start( "zmb_slide_loop", Controller.WorldPosition );
			}
		}
		if ( _rides && _ride.IsValid() ) _ride.Position = Controller.WorldPosition;
	}
}
