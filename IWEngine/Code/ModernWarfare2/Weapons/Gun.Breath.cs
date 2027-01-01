namespace IWEngine.ModernWarfare2;

// Scopes sway along with the breath, which can be held for a while
public sealed partial class Gun
{
	/// <summary>How long the breath can be held, how long it takes to get it back, and how much worse it is after holding it for too long.</summary>
	const float BreathTime = 4.5f, GaspTime = 1.5f, GaspSway = 3;
	/// <summary>Degrees and radians per second for the game's units of sway.</summary>
	const float ScopeSway = 0.011f, ScopeSpeed = 0.9f;
	const string BreathKey = "run";

	float _air = BreathTime, _steady = 1, _swayTime;
	bool _holdsBreath;
	Vector2 _swayed;

	/// <summary>Whether holding the breath would do anything.</summary>
	internal bool CanSteady => InScope && !_holdsBreath && _air > 1 && Kind is { HasScreen: false };

	void SwayScope()
	{
		if ( !IsLocal || Kind is not { } kind ) return;
		float most = BreathTime + (Match.Has( Owner, Perks.IronLungs ) ? Perks.BreathMore : 0);
		if ( !InScope || kind.HasScreen || Match.IsFrozen )
		{
			(_holdsBreath, _swayed) = (false, default);
			_air = MathF.Min( most, _air + Time.Delta * most / GaspTime );
			return;
		}
		bool holds = Input.Down( BreathKey ) && (_holdsBreath ? _air > 0 : Input.Pressed( BreathKey ) && _air > 1);
		if ( holds != _holdsBreath ) Sounds?.PlayFlat( holds ? "weap_sniper_breathin" : _air <= 0 ? "weap_sniper_breathgasp" : "weap_sniper_breathout" );
		bool gasps = !holds && _air < most * 0.4f;
		_holdsBreath = holds;
		_air = Math.Clamp( _air + Time.Delta * (holds ? -1 : most / GaspTime / 3), 0, most );
		_steady = MathX.Lerp( _steady, holds ? 0.04f : gasps ? GaspSway : 1, MathF.Min( 1, Time.Delta * 4 ) );
		var (amount, speed) = kind.Weapon.AimIdle;
		_swayTime += Time.Delta * MathF.Max( 0.4f, speed ) * ScopeSpeed;
		float much = amount * ScopeSway * _steady * (Owner.IsDucking ? 0.6f : 1);
		var sway = new Vector2( MathF.Sin( _swayTime * 0.7f ) * much, MathF.Sin( _swayTime ) * much * 0.7f );
		// It moves the whole view, so shots go where the scope points
		if ( _swayed != default ) Owner.EyeAngles += new Angles( sway.y - _swayed.y, sway.x - _swayed.x, 0 );
		_swayed = sway;
	}
}
