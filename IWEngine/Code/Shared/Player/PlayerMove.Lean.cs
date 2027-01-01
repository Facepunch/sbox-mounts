namespace IWEngine;

// Looking around corners
public abstract partial class PlayerMove
{
	// The game's own numbers: how far one can go, that it's less for those who lie, how long it takes, and what that does
	internal const float MostLean = 0.5f, LeanSpeed = MostLean / 0.3f;
	const float ProneLean = 0.25f, LeanFar = 20, LeanRoll = 16, HeadWide = 5;

	/// <summary>Which way the player wants to lean: 1 for right, -1 for left.</summary>
	private protected virtual int WantedLean => 0;
	/// <summary>Tell everyone else about it.</summary>
	private protected virtual void ShareLean( int side ) { }

	int _leans;
	float _leaned;

	/// <summary>How far, from -1 to 1. It gets slower at the end.</summary>
	internal float Lean => LeanShare( _leaned );
	internal static float LeanShare( float lean ) => (2 - MathF.Abs( lean )) * lean;

	/// <summary>How someone's head is turned to the side.</summary>
	internal static Rotation LeanTurn( float share ) => Rotation.FromAxis( Vector3.Forward, share * LeanRoll );

	/// <summary>Where that takes their eyes.</summary>
	internal static Vector3 LeanShift( float yaw, float lean ) => lean == 0 ? Vector3.Zero : (Rotation.FromYaw( yaw ) * LeanTurn( LeanShare( lean ) )).Right * LeanShare( MathF.Abs( lean ) ) * LeanFar * MathF.Sign( lean );

	internal void ShowLean( int side ) => _leans = Math.Clamp( side, -1, 1 );

	void TendLean()
	{
		if ( !Controller.IsValid() ) return;
		if ( !IsProxy )
		{
			int wanted = IsUsed && OnGround && !IsFrozen && !IsClimbing && !IsDown ? WantedLean : 0;
			if ( wanted != _leans )
			{
				_leans = wanted;
				ShareLean( wanted );
			}
		}
		float most = Stance == Stance.Prone ? ProneLean : MostLean, to = _leans * most;
		if ( _leans != 0 )
		{
			// Not with the head into a wall
			var eyes = Controller.WorldPosition + Vector3.Up * _eyes;
			var hit = Scene.Trace.Ray( eyes, eyes + LeanShift( Controller.EyeAngles.yaw, to ) ).Radius( HeadWide ).IgnoreGameObjectHierarchy( Controller.GameObject ).WithoutTags( "trigger", "playercontroller", "player", "npc", "projectile", "ragdoll" ).Run();
			if ( hit.Hit ) to *= hit.StartedSolid ? 0 : hit.Fraction;
		}
		_leaned = _leaned.Approach( to, LeanSpeed * Time.Delta );
	}
}
