namespace IWEngine.CallOfDuty;

/// <summary>The noise of a gun that shoots without a pause: one recording that goes on for as long as shots come, and another one for the end.</summary>
sealed class FireLoop
{
	SoundHandle _sound;
	GameObject _source;
	string _stop;
	float _gap;
	RealTimeSince _since;

	/// <param name="source">Whose gun it is, or nothing for the player's own.</param>
	public void Shoot( SoundLibrary sounds, Formats.WeaponFile gun, GameObject source )
	{
		if ( gun.LoopSound is not { } loop || sounds is null ) return;
		(_since, _gap) = (0, MathF.Max( 0.14f, gun.FireTime * 1.9f ));
		if ( _sound is { IsValid: true, IsStopped: false } ) return;
		(_source, _stop) = (source, gun.LoopStop);
		Play( sounds, gun.LoopStart );
		_sound = Play( sounds, loop );
	}

	SoundHandle Play( SoundLibrary sounds, string name ) => name is null ? null : _source is null ? sounds.PlayFlat( name ) : sounds.Play( name, _source, Vector3.Up * 50 );

	public void Tend( SoundLibrary sounds )
	{
		if ( _sound is null || _since < _gap ) return;
		End();
		if ( sounds is not null ) Play( sounds, _stop );
	}

	public void End()
	{
		_sound?.Stop( 0.05f );
		_sound = null;
	}
}
