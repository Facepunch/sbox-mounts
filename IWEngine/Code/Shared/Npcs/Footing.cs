namespace IWEngine;

/// <summary>
/// Keeps someone who walks by themselves on top of the ground. The engine's idea of where one can walk is flatter than
/// hilly ground. It would put them below it, from where they fall out of the map.
/// </summary>
sealed class Footing
{
	/// <summary>What the ground of a map itself has.</summary>
	internal const string LevelTag = "maplevel";
	/// <summary>How far above them to look for the ground at first, and then above where they last stood, so that they aren't put on top of what they only walk past.</summary>
	const float FirstLift = 62, StepLift = 24, LeastLift = 0.5f, MostRise = 40;
	/// <summary>The height that they last stood at.</summary>
	float? _stood;
	/// <summary>Whether they stood on the ground of the map itself a moment ago.</summary>
	bool _isLevel;

	/// <summary>They were put somewhere else.</summary>
	public void Forget() => (_stood, _isLevel) = (null, false);

	public void Keep( Component who, bool airborne )
	{
		var at = who.WorldPosition;
		// What moves them also puts them on top of things above their head at times
		bool leapt = _isLevel && at.z - _stood > MostRise && !airborne && who.GetComponent<NavMeshAgent>() is not { IsTraversingLink: true };
		float top = _stood is not { } stood ? at.z + FirstLift : leapt ? stood + StepLift : MathF.Max( at.z, stood ) + StepLift;
		var hit = who.Scene.Trace.Ray( at.WithZ( top ), at.WithZ( leapt ? top - MostRise * 2 : at.z - 4 ) ).WithTag( LevelTag ).Run();
		_isLevel = hit.Hit && !hit.StartedSolid && hit.Normal.z >= 0.5f;
		if ( !_isLevel ) return;
		_stood = hit.HitPosition.z;
		if ( !leapt && hit.HitPosition.z - at.z < LeastLift ) return;
		who.WorldPosition = hit.HitPosition;
		if ( who.GetComponent<Rigidbody>() is { } body && body.Velocity.z < 0 ) body.Velocity = body.Velocity.WithZ( 0 );
	}
}
