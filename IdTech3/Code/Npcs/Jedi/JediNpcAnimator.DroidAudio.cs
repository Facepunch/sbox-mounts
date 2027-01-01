using System.Text;

namespace IdTech3.jedi;

public sealed partial class JediNpcAnimator
{
	private sealed record DroidSoundEvent( float Time, string Path, int First, int Last, int Chance );
	private Dictionary<string, DroidSoundEvent[]> droidEvents;
	private string droidSequence, droidLoopPath;
	private float previousDroidSequenceTime;
	private SoundHandle droidLoop;
	private TimeUntil nextDroidChatter = 3;
	private int droidShots;
	private bool droidEngaged;

	private void UpdateDroidAudio( SkinnedModelRenderer renderer )
	{
		if ( Application.IsDedicatedServer || Npc.DroidSoundMount is not { IsMounted: true } soundMount ||
			Npc.Profile?.Model is not ("probe" or "interrogator" or "sentry" or "r2d2" or "r5d2" or "gonk" or "mouse" or "protocol" or "assassin_droid" or "saber_droid") )
			return;
		if ( Npc.Health <= 0 || Npc.IsKnockedDown )
		{
			StopDroidAudio();
			return;
		}

		string model = Npc.Profile.Model;
		string loop = model switch
		{
			"probe" => "sound/chars/probe/misc/probedroidloop.wav",
			"mouse" when Npc.BotVelocity.WithZ( 0 ).Length > 8 || Npc.Movement?.IsMoving == true => "sound/chars/mouse/misc/mouse_lp.wav",
			"interrogator" => "sound/chars/interrogator/misc/torture_droid_lp.wav",
			"sentry" => Npc.Engaged ? "sound/chars/sentry/misc/sentry_hover_2_lp.wav" : "sound/chars/sentry/misc/sentry_hover_1_lp.wav",
			"r2d2" or "r5d2" when renderer.Sequence.Name is "both_walk1" or "both_run1" =>
				model == "r2d2" ? "sound/chars/r2d2/misc/r2_move_lp.wav" : "sound/chars/r2d2/misc/r2_move_lp2.wav",
			_ => null
		};
		if ( loop != droidLoopPath )
		{
			droidLoop?.Stop();
			droidLoopPath = loop;
			droidLoop = JediWeaponEffects.Sound( soundMount, loop, Npc.WorldPosition, loop: true );
		}
		if ( droidLoop != null )
			droidLoop.Position = Npc.WorldPosition;

		if ( droidEngaged != Npc.Engaged )
		{
			droidEngaged = Npc.Engaged;
			string cue = model switch
			{
				"probe" when droidEngaged => "sound/chars/probe/misc/anger1.wav",
				"sentry" => droidEngaged ? "sound/chars/sentry/misc/sentry_shield_open.mp3" : "sound/chars/sentry/misc/sentry_shield_close.mp3",
				_ => null
			};
			JediWeaponEffects.Sound( soundMount, cue, Npc.WorldPosition );
		}
		if ( droidShots != Npc.ShotsFired )
		{
			droidShots = Npc.ShotsFired;
			string cue = model switch
			{
				"probe" => "sound/chars/probe/misc/fire.mp3",
				"interrogator" => "sound/chars/interrogator/misc/torture_droid_inject.mp3",
				"sentry" => "sound/weapons/blaster/fire.wav",
				_ => null
			};
			JediWeaponEffects.Sound( soundMount, cue, Npc.WorldPosition );
		}
		if ( nextDroidChatter <= 0 )
		{
			nextDroidChatter = model == "probe" ? Game.Random.Float( 4, 10 ) : Game.Random.Float( 2, 4 );
			string cue = model switch
			{
				"interrogator" when soundMount is JediOutcastMount => "sound/chars/interrogator/misc/talk.wav",
				"probe" => $"sound/chars/probe/misc/probetalk{Game.Random.Int( 1, 3 )}.mp3",
				"sentry" => $"sound/chars/sentry/misc/talk{Game.Random.Int( 1, 3 )}.wav",
				"r2d2" when loop != null => $"sound/chars/r2d2/misc/r2d2talk0{Game.Random.Int( 1, 3 )}.mp3",
				"r5d2" when loop != null => $"sound/chars/r5d2/misc/r5talk{Game.Random.Int( 1, 4 )}.mp3",
				"mouse" when loop != null => $"sound/chars/mouse/misc/mousego{Game.Random.Int( 1, 3 )}.mp3",
				"gonk" when renderer.Sequence.Name is "both_walk1" or "both_run1" => $"sound/chars/gonk/misc/gonktalk{Game.Random.Int( 1, 2 )}.mp3",
				_ => null
			};
			JediWeaponEffects.Sound( soundMount, cue, Npc.WorldPosition );
		}

		if ( droidEvents == null )
			droidEvents = LoadDroidEvents( soundMount, model );
		var sequence = renderer.Sequence.Name;
		float time = renderer.Sequence.Time;
		if ( sequence != null && droidEvents?.TryGetValue( sequence, out var events ) == true )
		{
			bool changed = droidSequence != sequence;
			bool wrapped = !changed && renderer.Sequence.Looping && time < previousDroidSequenceTime;
			float previous = changed ? -.001f : previousDroidSequenceTime;
			foreach ( var cue in events )
			{
				bool crossed = wrapped ? cue.Time > previous || cue.Time <= time : cue.Time > previous && cue.Time <= time;
				if ( !crossed || (cue.Chance > 0 && Game.Random.Int( 1, 100 ) > cue.Chance) )
					continue;
				var path = cue.Path.Contains( "%d" ) && cue.Last >= cue.First
					? cue.Path.Replace( "%d", Game.Random.Int( cue.First, cue.Last ).ToString() ) : cue.Path;
				JediWeaponEffects.Sound( soundMount, path, Npc.WorldPosition );
			}
		}
		droidSequence = sequence;
		previousDroidSequenceTime = time;
	}

	private static Dictionary<string, DroidSoundEvent[]> LoadDroidEvents( JediMount mount, string model )
	{
		string folder = $"models/players/{model}";
		var events = mount.ReadFile( $"{folder}/animevents.cfg" );
		var animations = mount.ReadFile( $"{folder}/animation.cfg" );
		var result = new Dictionary<string, DroidSoundEvent[]>( StringComparer.OrdinalIgnoreCase );
		if ( events == null || animations == null )
			return result;

		var clips = GlaSkeleton.ParseClips( Encoding.UTF8.GetString( animations ), int.MaxValue )
			.DistinctBy( clip => clip.Name ).ToDictionary( clip => clip.Name, StringComparer.OrdinalIgnoreCase );
		var cues = new Dictionary<string, List<DroidSoundEvent>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var line in Encoding.UTF8.GetString( events ).Split( '\n' ) )
		{
			var words = line.Split( "//" )[0].Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( words.Length < 7 || !words[1].Equals( "AEV_SOUND", StringComparison.OrdinalIgnoreCase ) ||
				!clips.TryGetValue( words[0], out var clip ) || !int.TryParse( words[2], out int frame ) ||
				frame < 0 || frame >= clip.Count || !int.TryParse( words[4], out int first ) ||
				!int.TryParse( words[5], out int last ) || !int.TryParse( words[6], out int chance ) )
				continue;
			if ( !cues.TryGetValue( clip.Name, out var list ) )
				cues.Add( clip.Name, list = new() );
			list.Add( new DroidSoundEvent( frame / MathF.Abs( clip.Fps ), words[3], first, last, chance ) );
		}
		foreach ( var clip in clips.Values )
		{
			if ( cues.TryGetValue( clip.Name, out var own ) )
				result[clip.Name] = own.OrderBy( cue => cue.Time ).ToArray();
			else if ( clips.Values.FirstOrDefault( other => other.Start == clip.Start && other.Count == clip.Count && other.Fps == clip.Fps && cues.ContainsKey( other.Name ) ) is { } matching )
				result[clip.Name] = cues[matching.Name].OrderBy( cue => cue.Time ).ToArray();
		}
		return result;
	}

	private void StopDroidAudio()
	{
		droidLoop?.Stop();
		droidLoop = null;
		droidLoopPath = null;
		droidSequence = null;
	}
}