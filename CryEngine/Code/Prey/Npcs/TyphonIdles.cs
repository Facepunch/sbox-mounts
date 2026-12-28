using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>What a Typhon does and says while nobody's there to fight, or while it looks for them. All of that is the host's.</summary>
public sealed partial class Typhon
{
	/// <summary>How near someone has to be for it to have a feeling that they are, in metres.</summary>
	const float Feels = 9;

	RobotLines lines;
	readonly Dictionary<Bark, float> said = new();
	float quietUntil;
	bool gaveUp, idled;
	TimeUntil nextFeeling;

	async Task Learn( PreyGameMount host )
	{
		if ( Voice.Of( Kind )?.Speaks is not null )
		{
			// Those that come together don't all begin to talk at once
			said[Bark.Wander] = Time.Now + Game.Random.Float( 4, 15 );
			lines = await host.GetLines();
		}
	}

	/// <summary>Has it say something that suits, if it has anything to say to that.</summary>
	/// <param name="must">Whatever else it's just saying can wait.</param>
	internal bool Say( Bark bark, bool must = false )
	{
		if ( lines is null || dying || Time.Now < quietUntil && !must || said.GetValueOrDefault( bark ) > Time.Now || Conversation.Busy( this ) )
			return false;
		var able = lines.For( Voice.Of( Kind ).Speaks, bark ).ToArray();
		if ( able.Length == 0 )
			return false;
		var rule = Game.Random.FromArray( able );
		said[bark] = Time.Now + System.MathF.Max( rule.Cooldown, 6 ) * Game.Random.Float( 1, 1.6f );
		var words = Game.Random.FromArray( rule.Sounds );
		quietUntil = Conversation.Begin( this, lines.LengthOf( words ) );
		Speak( words );
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Speak( string words ) => GetComponent<TyphonSounds>()?.Speak( words );

	/// <summary>Says what it thinks of how things have changed, and mutters to itself while they don't.</summary>
	void Talk( TyphonMood before )
	{
		if ( Mood != before )
		{
			if ( Mood == TyphonMood.Combat && before == TyphonMood.Idle )
				_ = Say( Game.Random.Float() < 0.5f ? Bark.Notice : Bark.Suspicious, true ) || Say( Bark.Suspicious, true );
			else if ( Mood == TyphonMood.Search )
				Say( Bark.Lost );
			else if ( Mood == TyphonMood.Idle && before == TyphonMood.Search )
			{
				gaveUp = true;
				Say( Bark.GaveUp );
			}
			return;
		}
		if ( Mood == TyphonMood.Combat || !nextFeeling || lines is null )
			return;
		nextFeeling = 1;
		if ( Mood == TyphonMood.Search )
			Say( Bark.Search );
		else if ( !Scene.GetAllComponents<PlayerController>().Any( x => DistanceTo( x.GameObject ) < Feels ) || !Say( Bark.Approach ) )
			Say( Bark.Wander );
	}

	/// <summary>Something for it to do where it stands, or null when it had better go somewhere.</summary>
	Move Idles()
	{
		var rig = Kind.Rig;
		if ( gaveUp && rig.GivesUp is { } sigh )
		{
			gaveUp = false;
			return sigh;
		}
		gaveUp = false;
		bool searches = Mood == TyphonMood.Search && rig.Searches.Length > 0;
		var shows = searches ? rig.Searches : rig.Fidgets;
		// It goes on after one or two of them. A Weaver only tends to its coral now and then
		if ( shows.Length == 0 || Game.Random.Float() > (idled ? 0.3f : searches ? 0.8f : shows.Length < 3 ? 0.35f : 0.65f) )
		{
			idled = false;
			return null;
		}
		idled = true;
		return Game.Random.FromArray( shows );
	}
}

/// <summary>Does something by itself for as long as nobody comes along.</summary>
public sealed class TyphonIdleSchedule : BaseSchedule
{
	internal Move Move { get; set; }
	protected override void OnStart() => AddTask( new TyphonMoveTask( Move, null ) { Calm = true } );
}
