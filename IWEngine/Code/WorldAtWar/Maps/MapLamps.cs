using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>The lamps of a map, and how bright each of them is without and with power.</summary>
sealed class MapLamps
{
	/// <summary>The scripts turn lamps up to this when the power comes, unless one says something else.</summary>
	const float Asylum = 2, Factory = 1.5f;
	/// <summary>The lamp that swings over a chair is always on.</summary>
	const float Swinging = 2.1f;
	/// <summary>Fires flicker between a quarter and all of their light. This is what that comes to.</summary>
	const float Fire = 0.625f;

	readonly ZoneLamp[] _lamps;
	readonly Vector3[] _dark, _powered;

	public MapLamps( ZoneLamp[] lamps, Dictionary<string, string>[] things )
	{
		_lamps = lamps;
		_dark = lamps.Select( x => new Vector3( x.Color[0], x.Color[1], x.Color[2] ) ).ToArray();
		_powered = _dark.ToArray();
		foreach ( var thing in things.Where( x => x.GetValueOrDefault( "classname" ) == "light" ) )
		{
			int index = thing.GetValueOrDefault( "pl#" ).ToInt( -1 );
			if ( index < 0 || index >= lamps.Length ) continue;
			var color = Vector3.Parse( thing.GetValueOrDefault( "_color" ) ?? "1 1 1" );
			switch ( thing.GetValueOrDefault( "targetname" ) )
			{
				case "fire_flicker":
					_dark[index] *= Fire;
					_powered[index] = thing.GetValueOrDefault( "script_noteworthy" ) == "elect_flicker" ? Vector3.Zero : _dark[index];
					break;
				case "elect_light":
					_dark[index] = Vector3.Zero;
					// Two of them only show where the box is
					_powered[index] = thing.ContainsKey( "script_noteworthy" ) ? Vector3.Zero : color * Asylum;
					break;
				case "light_electric":
					_powered[index] = color * thing.GetValueOrDefault( "script_float" ).ToFloat( Factory );
					break;
				case "lamp_light":
					_dark[index] = _powered[index] = color * Swinging;
					break;
			}
		}
	}

	/// <summary>Whether the power changes anything.</summary>
	public bool Changes => !_dark.SequenceEqual( _powered );

	public bool IsSun( int lamp ) => lamp < _lamps.Length && _lamps[lamp].Shape == ZoneLamp.Kind.Sun;
	public Vector3 ColorOf( int lamp, bool powered ) => lamp >= _lamps.Length ? Vector3.Zero : (powered ? _powered : _dark)[lamp];
	public float Shine( int lamp, Vector3 at, Vector3 facing ) => lamp >= _lamps.Length ? 0 : _lamps[lamp].Shine( at.x, at.y, at.z, facing.x, facing.y, facing.z );
}
