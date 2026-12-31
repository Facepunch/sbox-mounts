namespace IWEngine.ModernWarfare2;

// Pulling oneself up onto ledges and over walls
public sealed partial class SoldierMove
{
	/// <summary>Between what one can step on and what's out of reach.</summary>
	const float LeastLedge = 20, MostLedge = 66, LedgeReach = 26;
	const float ClimbTime = 0.65f, HopTime = 0.45f, FastClimb = 0.6f;

	(Vector3 From, Vector3 To, float Time)? _climb;
	float _climbed;
	RealTimeSince _sinceLooked = 1;
	Vector3? _ledge;

	internal bool IsClimbing => _climb is not null;
	/// <summary>There's something to climb right in front of them.</summary>
	internal bool CanClimb => !IsProxy && IsUsed && _climb is null && _ledge is not null;

	void TendClimb( Vector3 input )
	{
		if ( _climb is not null ) return;
		if ( _sinceLooked > 0.05f ) (_ledge, _sinceLooked) = (Stance == Stance.Standing && !Match.IsFrozen && !Match.IsDown( Controller ) ? FindLedge() : null, 0);
		if ( _ledge is not { } to || !Input.Pressed( "jump" ) || input.x <= 0 && !Controller.IsOnGround ) return;
		float time = (to.z - Controller.WorldPosition.z > 40 ? ClimbTime : HopTime) * (Match.Has( Controller, Perks.FastMantle ) ? FastClimb : 1);
		(_climb, _climbed, _ledge) = ((Controller.WorldPosition, to, time), 0, null);
		Game?.Speaker?.PlayAt( "gear_rattle_plr_mantle", Controller.WorldPosition + Vector3.Up * 40 );
	}

	Vector3? FindLedge()
	{
		var (feet, ahead) = (Controller.WorldPosition, Rotation.FromYaw( Controller.EyeAngles.yaw ).Forward);
		SceneTraceResult look( Vector3 from, Vector3 to, float side, float high ) => Scene.Trace.Box( new BBox( new Vector3( -side, -side, 0 ), new Vector3( side, side, high ) ), from, to ).IgnoreGameObjectHierarchy( Controller.GameObject ).WithTag( "world" ).WithoutTags( "trigger" ).Run();
		// Something in the way that isn't just a slope
		var wall = look( feet + Vector3.Up * LeastLedge, feet + Vector3.Up * LeastLedge + ahead * LedgeReach, 6, 30 );
		if ( !wall.Hit || wall.StartedSolid || wall.Normal.z > 0.3f || Vector3.Dot( wall.Normal, ahead ) > -0.6f ) return null;
		var beyond = wall.EndPosition.WithZ( feet.z ) + ahead * 16;
		var top = look( beyond + Vector3.Up * (MostLedge + 4), beyond + Vector3.Up * LeastLedge, 6, 2 );
		if ( !top.Hit || top.StartedSolid || top.Normal.z < 0.7f ) return null;
		var at = top.EndPosition + Vector3.Up;
		// Room above the head, and for a crouched player up there
		if ( look( feet + Vector3.Up * 2, feet.WithZ( at.z ), 10, 48 ).Hit || look( at, at + Vector3.Up, 12, CrouchHeight - 2 ).StartedSolid ) return null;
		return at;
	}

	public override void PrePhysicsStep()
	{
		base.PrePhysicsStep();
		if ( _climb is not { } climb || IsProxy ) return;
		_climbed += Time.Delta / climb.Time;
		// Up first, and then onto it
		float up = MathF.Min( 1, _climbed / 0.65f ), on = Math.Clamp( (_climbed - 0.45f) / 0.55f, 0, 1 );
		up = up * up * (3 - 2 * up);
		var at = Vector3.Lerp( climb.From, climb.To, on ).WithZ( MathX.Lerp( climb.From.z, climb.To.z, up ) );
		Controller.WorldPosition = at;
		if ( Controller.Body.IsValid() ) Controller.Body.Velocity = Vector3.Zero;
		if ( _climbed >= 1 || Match.IsDown( Controller ) ) _climb = null;
	}
}
