using System;

namespace Source1.R2;

/// <summary>
/// An IMC titan pilot's radio lines, from datatable/titan_boss_lines: a character's lines by event, as RunBossConversation plays
/// them. A boss speaks as themselves (Kane, Ash...); a henchman titan as one of the eight generic pilots (Generic1 to 8), as
/// GetGenericPilotName picks. Events: post_intro on first seeing an enemy, NsegmentsLeft / 1segmentLeft as its health falls
/// by a segment, doomed, death, and a boss's random line every 20 to 30 seconds (DelayNextBossRandomLine). Low on health (doomed
/// or one segment left) an event's _boss1segmentLeft lines are used where there are some; a line not yet said is preferred,
/// then the event's _backup lines, then the one said longest ago (GetBestAlias). Lines play as radio to players nearby, with
/// their subtitles.
/// </summary>
[Title( "Titanfall 2 Titan Chatter" )]
[Category( "Titanfall 2" )]
public sealed class TitanChatter : Component, Component.IDamageable.IEvents
{
	/// <summary>The datatable character, or "Generic" for one of the generic pilots at random.</summary>
	[Property] public string Character { get; set; } = "Generic";

	/// <summary>The health of one segment of its health bar (healthPerSegment).</summary>
	[Property] public float Segment { get; set; } = 1500;

	/// <summary>How near a player has to be to hear it on the radio.</summary>
	const float Reach = 8000;
	const int GenericPilots = 8;

	static Dictionary<string, Dictionary<string, string[]>> _lines;
	static readonly HashSet<string> Said = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, RealTimeSince> LastSaid = new( StringComparer.OrdinalIgnoreCase );
	static RealTimeSince _sinceAnyLine = 100;

	string _speaker;
	bool _introduced, _doomed;
	int _segments;
	TimeUntil _nextRandom;

	Titan Titan => GetComponent<Titan>();

	protected override void OnStart()
	{
		if ( Networking.IsHost )
			_speaker = Character == "Generic" ? $"Generic{Game.Random.Int( 1, GenericPilots )}" : Character;
	}

	static Dictionary<string, string[]> LinesOf( string speaker )
	{
		if ( _lines is null )
		{
			if ( (Sandbox.Mounting.Directory.Get( "r2" ) as Mount)?.Assets is not { } assets )
				return null;
			_lines = assets.ReadDataTable( "datatable/titan_boss_lines.rpak" )
				.GroupBy( row => row.GetValueOrDefault( "characterName" ) ?? "", StringComparer.OrdinalIgnoreCase )
				.ToDictionary( g => g.Key, g => g.GroupBy( row => row.GetValueOrDefault( "event" ) ?? "", StringComparer.OrdinalIgnoreCase )
					.ToDictionary( e => e.Key, e => e.Select( row => row.GetValueOrDefault( "audio" ) ).Where( x => !string.IsNullOrEmpty( x ) ).ToArray(),
						StringComparer.OrdinalIgnoreCase ), StringComparer.OrdinalIgnoreCase );
		}
		return speaker is not null && _lines.TryGetValue( speaker, out var lines ) ? lines : null;
	}

	int Segments => Titan?.Npc is { } npc ? (int)MathF.Ceiling( Math.Max( npc.Health, 0 ) / Math.Max( Segment, 1 ) ) : 0;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Titan is not { Npc: { Health: > 0 } npc } titan )
			return;
		if ( !_introduced )
		{
			if ( npc.Senses?.FindBestTarget() is null )
				return;
			_introduced = true;
			_segments = Segments;
			_nextRandom = Game.Random.Float( 20, 30 );
			Run( "post_intro" );
			return;
		}
		if ( titan.Doomed && !_doomed )
		{
			_doomed = true;
			Run( "doomed" );
		}
		else if ( !titan.Doomed && Segments is var segments && segments < _segments && segments > 0 )
		{
			_segments = segments;
			Run( segments == 1 ? "1segmentLeft" : $"{segments}segmentsLeft" );
		}
		if ( _nextRandom )
		{
			_nextRandom = Game.Random.Float( 20, 30 );
			Run( "random" );
		}
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		if ( e.Victim == GameObject && Networking.IsHost && _introduced )
			Run( "death", urgent: true );
	}

	void Run( string conversation, bool urgent = false )
	{
		if ( LinesOf( _speaker ) is not { } lines )
			return;
		// Lines don't talk over each other, but its end and its doom always get through.
		if ( !urgent && conversation != "doomed" && _sinceAnyLine < 4 )
			return;
		var low = Titan is { } titan && (titan.Doomed || Segments <= 1);
		if ( low && lines.ContainsKey( conversation + "_boss1segmentLeft" ) )
			conversation += "_boss1segmentLeft";
		if ( !lines.TryGetValue( conversation, out var aliases ) || aliases.Length == 0 )
			return;
		var fresh = aliases.FirstOrDefault( x => !Said.Contains( x ) );
		if ( fresh is null && lines.TryGetValue( conversation.Replace( "_boss1segmentLeft", "" ) + "_backup", out var backup ) && backup.Length > 0 )
		{
			aliases = backup;
			fresh = aliases.FirstOrDefault( x => !Said.Contains( x ) );
		}
		var alias = fresh ?? aliases.OrderByDescending( x => LastSaid.TryGetValue( x, out var since ) ? (float)since : float.MaxValue ).ThenBy( _ => Game.Random.Float() ).First();
		Said.Add( alias );
		LastSaid[alias] = 0;
		_sinceAnyLine = 0;
		Say( alias );
	}

	/// <summary>Played as radio from each nearby player, so it carries on after the titan is gone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Say( string alias )
	{
		if ( Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy ) is not { } player || player.WorldPosition.Distance( WorldPosition ) > Reach )
			return;
		MilesPlayer.Play( alias, player.GameObject, world: false );
	}
}
