namespace IdTech3.jedi;

/// <summary>View-relative eight-way movement for an imported single-saber body.</summary>
public static class JediPlayerLocomotion
{
	public readonly record struct Pose( string Sequence, float LegYaw, float Playback, bool MirrorLegs = false );
	public static Pose Select( Vector3 velocity, Vector3 intent, bool grounded, bool ducked, bool ignited )
	{
		float speed = velocity.WithZ( 0 ).Length;
		if ( !grounded )
			return new( velocity.z > 0 ? "both_jump1" : "both_inair1", 0, 1 );
		if ( speed < 8 )
			return new( ducked ? "both_crouch1idle" : ignited ? "both_stand2" : "both_stand1", 0, 1 );
		var direction = intent.WithZ( 0 ).Length > 8 ? intent : velocity;
		bool sideways = Math.Abs( direction.x ) < Math.Abs( direction.y ) * .25f;
		bool backward = direction.x < -8 && !sideways;
		bool running = speed > 160;
		float yaw = sideways ? 0 : Math.Clamp( MathF.Atan2( direction.y, backward ? -direction.x : direction.x ) * 180 / MathF.PI, -60, 60 ) * (backward ? -1 : 1);
		string sequence = ducked ? (backward ? "both_crouch1walkback" : "both_crouch1walk")
			: sideways ? (running ? (direction.y > 0 ? "both_runstrafe_left1" : "both_runstrafe_right1") : (direction.y > 0 ? "both_strafe_left1" : "both_strafe_right1"))
			: backward ? (running ? (ignited ? "both_runback2" : "both_runback1") : (ignited ? "both_walkback2" : "both_walkback1"))
			: running ? (ignited ? "both_run2" : "both_run1") : (ignited ? "both_walk2" : "both_walk1");
		return new( sequence, yaw, Math.Clamp( speed / (running ? 250 : 125), .5f, 1.5f ), sideways && running && !ducked && direction.y > 0 );
	}
}
