using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// The game's sound effects, played where they come from. The PC version plays them all at one volume and only asks how far
/// off the player is, each in its own way; here that's how far they carry. Nothing is heard in the editor's view.
/// </summary>
static class Effects
{
	/// <summary>How far most of them carry, in game units (0x005A0120).</summary>
	public const float Usual = 800;

	/// <summary>Whether something there is heard (engine units; the reach in game units).</summary>
	static bool Heard( Scene scene, Vector3 at, float reach ) =>
		!scene.IsEditor && scene.Camera is { } camera && camera.WorldPosition.Distance( at ) < reach * Conv.Scale;

	/// <summary>Plays one by its number in the game's list, if it's heard from there.</summary>
	public static SoundHandle Play( Scene scene, uint id, Vector3 at, float reach = Usual, float volume = 1 )
	{
		if ( !Heard( scene, at, reach ) || CrazyTaxiMount.Current?.SoundAt( id ) is not { } file ) return null;
		var sound = Sound.PlayFile( file );
		if ( !sound.IsValid() ) return null;
		sound.Position = at;
		sound.Distance = reach * Conv.Scale;
		sound.Volume *= volume;
		return sound;
	}

	/// <summary>A sound that goes on while what makes it is near.</summary>
	public sealed class Loop( uint id, float reach = Usual )
	{
		SoundHandle _sound;
		float _full;

		/// <summary>Where it's coming from now, or nowhere.</summary>
		public void From( Scene scene, Vector3? source, float volume = 1 )
		{
			if ( source is not { } at || !Heard( scene, at, reach ) ) { Stop(); return; }
			if ( _sound is null || !_sound.IsValid() || _sound.IsStopped )
			{
				_sound = Play( scene, id, at, reach );
				_full = _sound?.Volume ?? 0;
			}
			else _sound.Position = at;
			if ( _sound is not null && volume != 1 ) _sound.Volume = _full * volume;
		}

		public void Stop()
		{
			_sound?.Stop( 0.1f );
			_sound = null;
		}
	}
}
