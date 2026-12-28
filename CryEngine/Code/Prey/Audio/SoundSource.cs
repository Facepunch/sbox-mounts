using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Audio;

namespace Prey.Audio;

/// <summary>The recordings that have been used so far, ready to play. Main thread, other than for reading them.</summary>
internal sealed class SoundShelf( SoundBanks banks )
{
	readonly Dictionary<(uint Media, int Muffled, bool Endless), Task<SoundFile>> ready = new();
	readonly Dictionary<SoundFile, (float Length, float Level)> known = new( ReferenceEqualityComparer.Instance );

	public SoundBanks Banks => banks;

	/// <summary>One to play now, or null when it's still being read or can't be.</summary>
	public SoundFile Take( uint media, float muffled, bool endless, out bool failed )
	{
		var task = Get( media, muffled, endless );
		failed = task.IsCompleted && (!task.IsCompletedSuccessfully || task.Result is null);
		return task.IsCompletedSuccessfully ? task.Result : null;
	}

	/// <summary>How long one of them is, in seconds. The engine only says so for those it has loaded.</summary>
	public float LengthOf( SoundFile file ) => known.GetValueOrDefault( file ).Length;

	/// <summary>How loud one of them is by itself while there's something to hear in it, of 1.</summary>
	public float LevelOf( SoundFile file ) => known.GetValueOrDefault( file ).Level;

	static float LevelOf( WwiseVorbis.Sound sound )
	{
		// The louder half of it, as there are pauses in what's said
		int part = Math.Max( sound.Rate / 20, 1 );
		var powers = new List<float>();
		for ( int from = 0; from + part <= sound.Samples.Length; from += part )
		{
			float sum = 0;
			for ( int i = from; i < from + part; i++ )
				sum += sound.Samples[i] / 32768f * (sound.Samples[i] / 32768f);
			powers.Add( sum / part );
		}
		return powers.Count == 0 ? 0 : MathF.Sqrt( powers.OrderByDescending( x => x ).Take( (powers.Count + 1) / 2 ).Average() );
	}

	/// <summary>Reads what events play ahead of time, one by one, so that it's there at once when they happen.</summary>
	public async Task Prepare( IEnumerable<string> events )
	{
		foreach ( var cue in events.SelectMany( banks.Find ).Where( x => x.Kind == CueKind.Play ).ToArray() )
		{
			if ( banks.Node( cue.Target ) is not { } node )
				continue;
			float muffled = 0;
			for ( var up = banks.Node( node.Parent ); up is not null; up = banks.Node( up.Parent ) )
				muffled += up.Muffled;
			await Prepare( node, muffled, 0 );
		}
	}

	async Task Prepare( SoundNode node, float muffled, int depth )
	{
		if ( node is null || depth > 16 )
			return;
		muffled += node.Muffled;
		if ( node.Kind == NodeKind.Sound )
			await Get( node.Media, muffled, node.Endless );
		else
			foreach ( uint id in node.Children )
				await Prepare( banks.Node( id ), muffled, depth + 1 );
	}

	Task<SoundFile> Get( uint media, float muffled, bool endless )
	{
		// Close enough is the same
		var key = (media, muffled < 5 ? 0 : (int)MathF.Round( muffled / 5 ) * 5, endless);
		if ( !ready.TryGetValue( key, out var task ) )
			ready[key] = task = Make( media, key.Item2, endless );
		return task;
	}

	async Task<SoundFile> Make( uint media, int muffled, bool endless )
	{
		try
		{
			var (sound, level) = await GameTask.RunInThreadAsync( () =>
			{
				var read = banks.HasMedia( media ) ? banks.Decode( media, muffled ) : null;
				return (read, read is null || endless ? 0 : LevelOf( read ));
			} );
			await GameTask.MainThread();
			if ( sound is null )
				return null;
			var file = Create( sound, $"{PreyGameMount.Id}/{media}_{muffled}{(endless ? "_loop" : "")}.vsnd", endless );
			known[file] = ((float)sound.Samples.Length / MathF.Max( sound.Rate, 1 ), level);
			return file;
		}
		catch ( OperationCanceledException )
		{
			// Someone left a game just then. It can be read the next time
			ready.Remove( (media, muffled, endless) );
			return null;
		}
		catch ( Exception )
		{
			return null;
		}
	}

	internal static SoundFile Create( WwiseVorbis.Sound sound, string name, bool endless )
	{
		var data = new byte[sound.Samples.Length * 2];
		Buffer.BlockCopy( sound.Samples, 0, data, 0, data.Length );
		return SoundFile.FromPcm( name, data, new SoundFile.PcmOptions { Channels = 1, Rate = (uint)sound.Rate, Bits = 16, Loop = endless } );
	}
}

/// <summary>
/// What's to be heard from one place, such as an alien. It plays the game's own events: those pick from a few recordings,
/// layer them, keep going, or change with what the alien is up to. Main thread only.
/// </summary>
internal sealed class SoundSource( SoundShelf shelf )
{
	readonly List<Playing> playing = new();
	readonly List<(double At, Cue Cue, Vector3? Place)> waiting = new();
	readonly Dictionary<uint, uint> switches = new();
	readonly Dictionary<string, double> played = new( StringComparer.OrdinalIgnoreCase );

	static Mixer mixer;

	/// <summary>Where it is.</summary>
	public Vector3 Position { get; set; }

	/// <summary>How much louder or quieter all of it is.</summary>
	public float Loudness { get; set; } = 1;

	/// <summary>Nothing from here gets louder than this by itself, of 1. What's quieter stays as it is.</summary>
	public float Ceiling { get; set; } = float.MaxValue;

	/// <summary>Something that its events would play, but had better not.</summary>
	public uint Unwanted { get; set; }

	/// <summary>Whether anything is to be heard, or about to be.</summary>
	public bool Active => playing.Count > 0 || waiting.Count > 0;

	static double Now => RealTime.NowDouble;

	/// <summary>Has one of the game's events happen here, or at a place of its own. The same twice in a blink is once.</summary>
	public void Play( string name, Vector3? place = null )
	{
		if ( name is null || Application.IsHeadless || played.TryGetValue( name, out var last ) && Now - last < 0.12 )
			return;
		played[name] = Now;
		foreach ( var cue in shelf.Banks.Find( name ) )
		{
			if ( cue.Kind == CueKind.Play && cue.Target == Unwanted || cue.Chance < 1 && Game.Random.Float() > cue.Chance )
				continue;
			if ( cue.Delay > 0 )
				waiting.Add( (Now + cue.Delay, cue, place) );
			else
				Do( cue, place );
		}
	}

	void Do( Cue cue, Vector3? place )
	{
		switch ( cue.Kind )
		{
			case CueKind.Play:
				if ( shelf.Banks.Node( cue.Target ) is not { } node )
					break;
				// The mixers above it have their say too
				float volume = 0, pitch = 0, muffled = 0;
				for ( var up = shelf.Banks.Node( node.Parent ); up is not null; up = shelf.Banks.Node( up.Parent ) )
				{
					volume += up.Volume;
					pitch += up.Pitch;
					muffled += up.Muffled;
				}
				playing.Add( new Playing( this, node, new Tone( volume, pitch, muffled, shelf.Banks.FadingOf( node ) ), cue.Fade, place ) );
				break;

			case CueKind.Stop:
				foreach ( var one in playing )
					one.StopUnder( cue.Target, MathF.Max( cue.Fade, 0.05f ) );
				break;

			case CueKind.Switch:
				switches[cue.Target] = cue.Value;
				break;
		}
	}

	/// <summary>Ends what an event of the game's began, such as what goes on by itself.</summary>
	public void End( string name, float fade = 0.4f )
	{
		if ( name is null )
			return;
		foreach ( var cue in shelf.Banks.Find( name ).Where( x => x.Kind == CueKind.Play ) )
		{
			waiting.RemoveAll( x => x.Cue == cue );
			foreach ( var one in playing )
				one.StopUnder( cue.Target, fade );
		}
	}

	/// <summary>Stops everything.</summary>
	public void Stop( float fade = 0.2f )
	{
		waiting.Clear();
		foreach ( var one in playing )
			one.Stop( fade );
		playing.Clear();
	}

	public void Update()
	{
		for ( int i = waiting.Count - 1; i >= 0; i-- )
		{
			var (at, cue, place) = waiting[i];
			if ( at > Now )
				continue;
			waiting.RemoveAt( i );
			Do( cue, place );
		}

		foreach ( var one in playing )
			one.Update();
		playing.RemoveAll( x => x.Done );
	}

	/// <summary>How something is to sound, with all that's above it counted in.</summary>
	readonly record struct Tone( float Volume, float Pitch, float Muffled, Fading Fading )
	{
		public Tone With( SoundNode node ) => new(
			Volume + node.Volume + Game.Random.Float( node.VolumeRange.Least, node.VolumeRange.Most ),
			Pitch + node.Pitch + Game.Random.Float( node.PitchRange.Least, node.PitchRange.Most ),
			Muffled + node.Muffled, Fading );
	}

	/// <summary>A node that's being played, along with what it has playing under it.</summary>
	sealed class Playing
	{
		readonly SoundSource source;
		readonly SoundNode node;
		readonly Tone tone;
		readonly Vector3? place;
		readonly float fadeIn;
		readonly List<Playing> children = new();
		readonly double begins;
		SoundHandle handle;
		float loudness;
		double nextAt = double.MaxValue;
		uint chosen;
		uint last;
		bool started, over;

		public bool Done { get; private set; }

		public Playing( SoundSource source, SoundNode node, Tone above, float fadeIn, Vector3? place )
		{
			(this.source, this.node, this.place, this.fadeIn) = (source, node, place, fadeIn);
			tone = (above with { Fading = node.Fading != 0 ? source.Banks.FadingOf( node ) : above.Fading }).With( node );
			begins = Now + node.Delay;
			Update();
		}

		Vector3 Position => place ?? source.Position;
		float Reach => (tone.Fading?.Reach ?? 30) * Space.Metre;
		bool Reaches => Sound.Listener.Position.Distance( Position ) < Reach * 1.15f;

		/// <summary>Seconds left of it, or as good as forever.</summary>
		float Left
		{
			get
			{
				if ( Done )
					return 0;
				if ( node.Kind != NodeKind.Sound )
					return node.Series || node.Kind == NodeKind.Switch || children.Count == 0 ? float.MaxValue : children.Max( x => x.Left );
				return handle is null || node.Endless || handle.SoundFile is not { } file ? float.MaxValue : MathF.Max( source.Shelf.LengthOf( file ) / MathF.Max( handle.Pitch, 0.01f ) - handle.Time, 0 );
			}
		}

		/// <summary>Seconds that it takes from beginning to end, or 0 when that's not known yet.</summary>
		float Whole => node.Kind != NodeKind.Sound ? children.Count == 0 ? 0 : children.Max( x => x.Whole )
			: handle is null || handle.SoundFile is not { } file ? 0 : source.Shelf.LengthOf( file ) / MathF.Max( handle.Pitch, 0.01f );

		void Add( uint id, float fade )
		{
			if ( source.Banks.Node( id ) is { } child )
				children.Add( new Playing( source, child, tone, fade, place ) );
		}

		public void Update()
		{
			if ( Done || Now < begins )
				return;

			if ( node.Kind == NodeKind.Sound )
			{
				UpdateSound();
				return;
			}

			foreach ( var child in children )
				child.Update();
			children.RemoveAll( x => x.Done );

			switch ( node.Kind )
			{
				case NodeKind.Pick when node.Series:
					UpdateSeries();
					return;

				case NodeKind.Pick:
					if ( !started && node.Children.Length > 0 )
						Add( Choose(), fadeIn );
					break;

				case NodeKind.Switch:
				{
					uint now = source.switches.GetValueOrDefault( node.Group, node.Default );
					if ( started && now == chosen )
						break;
					// What went with how it was before gives way
					foreach ( var child in children )
						child.Stop( 0.4f );
					children.Clear();
					foreach ( uint id in Cases( now ) )
						Add( id, started ? 0.4f : fadeIn );
					chosen = now;
					break;
				}

				default:
					if ( !started )
						foreach ( uint id in node.Children )
							Add( id, fadeIn );
					break;
			}

			started = true;
			// A switch waits for the next change, if there's anything endless about it
			if ( children.Count == 0 && !(node.Kind == NodeKind.Switch && node.Children.Any( IsEndless )) )
				Done = true;
		}

		bool IsEndless( uint id ) => source.Banks.Node( id ) is { } other && (other.Endless || other.Series || other.Kind != NodeKind.Sound && other.Children.Any( IsEndless ));

		uint[] Cases( uint value ) => node.Cases is null ? Array.Empty<uint>() : node.Cases.GetValueOrDefault( value ) ?? node.Cases.GetValueOrDefault( node.Default ) ?? Array.Empty<uint>();

		/// <summary>One of them, and not the same as the last.</summary>
		uint Choose()
		{
			var able = node.Children.Length > 1 ? node.Children.Where( x => x != last ).ToArray() : node.Children;
			return last = Game.Random.FromArray( able );
		}

		void UpdateSeries()
		{
			if ( node.Children.Length == 0 )
			{
				Done = true;
				return;
			}

			var latest = children.Count > 0 ? children[^1] : null;
			if ( latest is null && !Reaches )
				return;
			if ( !started )
			{
				started = true;
				Add( Choose(), fadeIn );
				nextAt = node.Step == SeriesStep.FromStart ? Now + MathF.Max( node.StepTime, 0.1f ) : double.MaxValue;
				return;
			}

			switch ( node.Step )
			{
				case SeriesStep.Fade or SeriesStep.FadeEvenly:
				{
					if ( latest is null )
					{
						Add( Choose(), 0 );
						break;
					}
					// Some are as short as the time that one takes to give way to the next
					float over = MathF.Min( node.StepTime, latest.Whole / 2 );
					if ( latest.Whole > 0 && latest.Left < over )
					{
						latest.Stop( MathF.Max( latest.Left, 0.05f ), true );
						Add( Choose(), over );
					}
					break;
				}

				case SeriesStep.FromStart:
					if ( Now >= nextAt && children.Count < 5 )
					{
						nextAt = Now + MathF.Max( node.StepTime, 0.1f );
						Add( Choose(), 0 );
					}
					break;

				default:
					if ( latest is not null )
						nextAt = double.MaxValue;
					else if ( nextAt == double.MaxValue && node.Step == SeriesStep.AfterPause )
						nextAt = Now + node.StepTime;
					else if ( node.Step != SeriesStep.AfterPause || Now >= nextAt )
						Add( Choose(), 0 );
					break;
			}
		}

		void UpdateSound()
		{
			if ( started )
			{
				if ( !handle.IsValid() || !handle.IsPlaying )
					Done = true;
				else
				{
					handle.Position = Position;
					if ( !over )
						handle.Volume = loudness * source.Loudness;
				}
				return;
			}

			bool late = !node.Endless && Now - begins > 0.5;
			// Too far off to be heard: only what goes on is worth beginning
			if ( over || late || !node.Endless && !Reaches )
			{
				Done = true;
				return;
			}

			var file = source.Shelf.Take( node.Media, tone.Muffled, node.Endless, out bool failed );
			if ( file is null )
			{
				Done = failed;
				return;
			}

			started = true;
			// The game turns its loudest down again further on
			loudness = MathF.Min( MathF.Pow( 10, tone.Volume / 20 ), 2 );
			if ( source.Shelf.LevelOf( file ) is > 0 and var level )
				loudness = MathF.Min( loudness, source.Ceiling / level );
			if ( loudness < 0.002f )
			{
				Done = true;
				return;
			}
			handle = Sound.PlayFile( file, loudness * source.Loudness, Math.Clamp( MathF.Pow( 2, tone.Pitch / 1200 ), 0.1f, 4 ), 0, fadeIn );
			if ( !handle.IsValid() )
			{
				Done = true;
				return;
			}
			handle.Position = Position;
			handle.Distance = Reach;
			handle.Falloff = CurveOf( tone.Fading );
			mixer = mixer is null ? Mixer.FindMixerByName( "Game" ) : mixer;
			if ( mixer is not null )
				handle.TargetMixer = mixer;
		}

		/// <param name="letEnd">It's still counted until it has faded.</param>
		public void Stop( float fade, bool letEnd = false )
		{
			over = true;
			foreach ( var child in children )
				child.Stop( fade, letEnd );
			if ( handle.IsValid() )
				handle.Stop( fade );
			if ( !letEnd )
				Done = true;
		}

		public void StopUnder( uint id, float fade )
		{
			if ( source.Banks.IsUnder( node.Id, id ) )
			{
				Stop( fade );
				return;
			}
			foreach ( var child in children )
				child.StopUnder( id, fade );
		}
	}

	SoundShelf Shelf => shelf;
	SoundBanks Banks => shelf.Banks;

	static readonly Dictionary<Fading, Curve> curves = new( ReferenceEqualityComparer.Instance );
	static readonly Curve plain = new( new Curve.Frame( 0, 1, 0, 1 ), new Curve.Frame( 1, 0, 1, 0 ) );

	static Curve CurveOf( Fading fading )
	{
		if ( fading is null )
			return plain;
		if ( !curves.TryGetValue( fading, out var curve ) )
		{
			// Straight from each point to the next, or it would swing past them
			var frames = fading.Levels.Select( ( x, i ) => new Curve.Frame( i / (float)Fading.Steps, x ) { Mode = Curve.HandleMode.Linear } ).ToArray();
			curves[fading] = curve = new Curve( frames );
		}
		return curve;
	}
}
