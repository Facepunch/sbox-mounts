namespace IWEngine;

/// <summary>
/// Remembers what everyone did in the last few seconds, and can show it again through the eyes of one of them. Every
/// computer does this for itself, with what it saw.
/// </summary>
[Hide]
public sealed partial class Replay : GameObjectSystem<Replay>
{
	/// <summary>How much is kept, a bit more than the longest replay needs.</summary>
	const float Memory = 10.5f;
	const float Pause = 1f / 30;
	/// <summary>Everything that moves and isn't a replay has this tag, so that cameras can leave it out.</summary>
	const string LiveTag = "iw_live";

	/// <summary>What someone or something was like at one moment.</summary>
	struct Sample
	{
		public float Time;
		public Vector3 Place, Eye;
		public Rotation Turn;
		public FigureState State;
		/// <summary>The name of the gun in the hands, or null.</summary>
		public string Gun;
	}

	/// <summary>One life of a soldier, or one flight of a grenade.</summary>
	sealed class Track
	{
		public Guid Id;
		/// <summary>Which soldier it was, or null for things.</summary>
		public string Look;
		/// <summary>What a thing looks like.</summary>
		public string Model;
		public readonly List<Sample> Samples = [];
		/// <summary>When he died, if he did, and the animation for it.</summary>
		public float? Died;
		public string Clip;
	}

	enum Happening { Shot, Strike, Sound, Effect, Streak }

	/// <param name="Who">Whoever did it, or nobody.</param>
	/// <param name="Name">Of the sound or effect.</param>
	readonly record struct Moment( float Time, Happening What, Guid Who, string Name, Transform Place, Vector3 To );

	readonly Dictionary<Guid, Track> _tracks = [];
	readonly List<Moment> _moments = [];
	/// <summary>The dead that lie around, and since when.</summary>
	readonly Dictionary<GameObject, float> _bodies = [];
	float _last;

	/// <summary>The match that's going on, or null.</summary>
	static IMatch Match => IWMount.Playing;
	bool Records => !Scene.IsEditor && !Application.IsDedicatedServer && Match is { ShowsKillcam: true };

	public Replay( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, -1004, Step, "IW engine killcam" );
		Listen( Stage.FinishUpdate, 5, PlaceView, "IW engine killcam" );
		Listen( Stage.FinishUpdate, 20, Record, "IW engine killcam" );
	}

	void Record()
	{
		if ( !Records )
		{
			if ( _tracks.Count > 0 && !IsBusy ) Forget();
			return;
		}
		var match = Match;
		float now = Time.Now;
		if ( now < _last ) Forget();
		if ( now - _last < Pause ) return;
		// Nobody knows for how long those have been there
		bool isFirst = _last == 0;
		_last = now;
		foreach ( var player in Scene.GetAllComponents<PlayerController>().Where( x => Sandbox.Npcs.BaseNpc.IsLiveTarget( x.GameObject ) ).ToArray() )
		{
			if ( match.SoldierOf( player ) is not { } who ) continue;
			var weapon = PlayerBody.WeaponOf( player );
			Add( new( player.GameObject, who.Id, null, player.EyeTransform.Position, match.StateOf( player, weapon ), (weapon as IHeldGun)?.Info?.Id ) );
		}
		foreach ( var seen in match.Watch().ToArray() ) Add( seen );
		foreach ( var body in Scene.Children.Where( x => x.Tags.Has( "ragdoll" ) ) ) _bodies.TryAdd( body, isFirst ? 0 : now );
		if ( !IsBusy ) Trim( now - Memory );
	}

	void Add( Sighting seen )
	{
		var thing = seen.Thing;
		if ( !thing.Tags.Has( LiveTag ) ) thing.Tags.Add( LiveTag );
		if ( !_tracks.TryGetValue( thing.Id, out var track ) ) track = _tracks[thing.Id] = new() { Id = thing.Id };
		(track.Look, track.Model) = (seen.Look, seen.Model);
		track.Samples.Add( new() { Time = Time.Now, Place = thing.WorldPosition, Turn = thing.WorldRotation, Eye = seen.Eye, State = seen.State, Gun = seen.Gun } );
	}

	void Trim( float oldest )
	{
		foreach ( var track in _tracks.Values.ToArray() )
		{
			int old = track.Samples.FindIndex( x => x.Time >= oldest );
			if ( old < 0 ) _tracks.Remove( track.Id );
			else track.Samples.RemoveRange( 0, old );
		}
		int past = _moments.FindIndex( x => x.Time >= oldest );
		_moments.RemoveRange( 0, past < 0 ? _moments.Count : past );
		foreach ( var body in _bodies.Keys.Where( x => !x.IsValid() ).ToArray() ) _bodies.Remove( body );
	}

	void Forget()
	{
		_tracks.Clear();
		_moments.Clear();
		_bodies.Clear();
		_last = 0;
	}

	// What others tell about. Those that return something want to know whether to leave it out, as a replay is on

	/// <summary>The replay itself is doing something.</summary>
	bool _own;

	bool Note( Happening what, Guid who, string name, Transform place, Vector3 to = default )
	{
		if ( _own ) return false;
		if ( Records ) _moments.Add( new( Time.Now, what, who, name, place, to ) );
		return IsOn;
	}

	/// <summary>Someone shot, or threw something.</summary>
	internal static void Shoots( GameObject who )
	{
		if ( who.IsValid() ) Current?.Note( Happening.Shot, who.Id, null, default );
	}

	internal static void Strikes( GameObject who )
	{
		if ( who.IsValid() ) Current?.Note( Happening.Strike, who.Id, null, default );
	}

	/// <summary>Whether that's the game that is played. Others have nothing to do with it.</summary>
	static bool IsPlayed( IWMount game ) => game is not null && Match?.Game == game;

	/// <summary>There is a sound somewhere.</summary>
	internal static bool Hears( IWMount game, string sound, Vector3 at ) => IsPlayed( game ) && Current?.Note( Happening.Sound, Guid.Empty, sound, new Transform( at ) ) == true;
	internal static bool Sees( IWMount game, string effect, Transform place ) => IsPlayed( game ) && Current?.Note( Happening.Effect, Guid.Empty, effect, place ) == true;
	internal static bool SeesStreak( IWMount game, Vector3 from, Vector3 to ) => IsPlayed( game ) && Current?.Note( Happening.Streak, Guid.Empty, null, new Transform( from ), to ) == true;
	/// <summary>Whether something that nobody needs to remember should be left out.</summary>
	internal static bool Hides( IWMount game ) => IsPlayed( game ) && Current is { IsOn: true, _own: false };

	/// <summary>Someone died.</summary>
	/// <param name="clip">The animation he falls with, or null when he just falls.</param>
	internal static void Falls( GameObject who, string clip )
	{
		if ( Current is { Records: true } replay && who.IsValid() && replay._tracks.TryGetValue( who.Id, out var track ) ) (track.Died, track.Clip) = (Time.Now, clip);
	}

	/// <summary>Do something as a part of the replay.</summary>
	internal static void AsOwn( Action what )
	{
		if ( Current is not { } replay ) return;
		bool before = replay._own;
		replay._own = true;
		try { what(); }
		finally { replay._own = before; }
	}
}
