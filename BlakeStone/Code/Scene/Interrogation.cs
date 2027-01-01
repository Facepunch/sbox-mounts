using Sandbox;
using System;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeActor
{
	internal bool Friendly => friendly;
	internal bool Informant => informant;
	internal bool Fighting => fighting;
	internal Conversation Conversation;
	internal void TurnHostile() => friendly = informant = false;
}

public sealed partial class BlakeWorld
{
	HintPools hints;
	bool localUse;

	void ServiceUse()
	{
		if ( Application.IsHeadless || Connection.Local == null ) return;
		bool down = Input.Down( "use" );
		if ( down == localUse ) return;
		localUse = down;
		if ( Networking.IsHost ) SetUse( Connection.Local, down );
		else Held( down );
	}

	[Rpc.Host]
	void Held( bool down )
	{
		if ( Rpc.Caller != null ) SetUse( Rpc.Caller, down );
	}

	void SetUse( Connection owner, bool down )
	{
		var kit = Inventory( owner );
		if ( kit.HeldUse == down ) return;
		kit.HeldUse = down;
		kit.AskAgain = -1;
	}

	static int Pick( int count ) => Game.Random.Int( 0, count - 1 );

	void Interrogate( PlayerController player, Supplies kit )
	{
		if ( !kit.HeldUse || Time.Now < kit.AskAgain ) return;
		if ( kit.AskAgain < 0 ) { kit.AskAgain = 0; return; }
		var npc = Scientist( player );
		if ( !npc.IsValid() ) return;
		var bank = ((BlakeStoneMount)Sandbox.Mounting.Directory.Get( "bstone" )).Hints;
		var talk = npc.Conversation ??= new();
		string text;
		if ( npc.Informant )
		{
			var gift = talk.Gift( kit, Pick );
			if ( gift.Cue >= 0 ) PlayCue( 64 + gift.Cue, player.WorldPosition );
			int percent = Stats.Locator;
			string body = gift.Text ?? (percent is > 96 and < 100 ? Locate( player ) :
				talk.Hint( bank, hints, 0, Areas.Number( Cell( npc.Position.x ), Cell( npc.Position.y ), out _ ), Pick ));
			text = "INTERROGATE: ^FC3aINFORMANT^FCa6\r\r" + body + "^XX";
			talk.Asked = true;
			kit.AskAgain = Time.Now + 20d / 70;
		}
		else
		{
			bool mean = talk.MustAttack || Game.Random.Float( 0, 1 ) < .5f;
			if ( mean ) { talk.Asked = true; npc.TurnHostile(); }
			else talk.MustAttack = true;
			text = "INTERROGATE:\r\r" + talk.Hint( bank, hints, mean ? 2 : 1, 0, Pick ) + "^XX";
			kit.AskAgain = Time.Now + 120d / 70;
		}
		Display( player, text, MessageGate.General, 2 * MessageGate.Standard );
		PlayCue( 64 + 43, player.WorldPosition );
	}

	BlakeActor Scientist( PlayerController player )
	{
		var pos = player.WorldPosition - WorldPosition;
		int x = Cell( pos.x ), y = Cell( pos.y ), bestCell = int.MaxValue;
		float best = Tile;
		BlakeActor result = null;
		foreach ( var npc in Actors )
		{
			if ( !npc.IsValid() || npc.Kind != "scientist" || !npc.Friendly || npc.Health <= 0 ) continue;
			var p = npc.Position;
			float half = npc.Def.Width / 2;
			if ( p.x + half < (x - 2) * Tile || p.x - half > (x + 3) * Tile ||
				p.y + half < (y - 2) * Tile || p.y - half > (y + 3) * Tile ) continue;
			var d = (p - pos).WithZ( 0 );
			float distance = Math.Min( Math.Abs( d.x ), Math.Abs( d.y ) );
			int cell = Cell( p.y ) * 64 + Cell( p.x );
			if ( distance > best || distance >= Tile || distance == best && cell >= bestCell ) continue;
			var up = Vector3.Up * 32;
			if ( Scene.Trace.Ray( player.WorldPosition + up, npc.WorldPosition + up )
				.IgnoreGameObjectHierarchy( player.GameObject ).IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger" ).Run().Hit ) continue;
			if ( npc.Fighting ) { npc.TurnHostile(); continue; }
			if ( Math.Abs( Math.IEEERemainder( d.EulerAngles.yaw - player.EyeAngles.yaw, 360 ) ) > 22 ) continue;
			best = distance;
			bestCell = cell;
			result = npc;
		}
		return result;
	}

	string Locate( PlayerController player )
	{
		static string Coords( Vector3 p ) => $"{Cell( p.x )},{Cell( p.y )}";
		string origin = Coords( player.WorldPosition - WorldPosition );
		foreach ( var npc in Actors )
		{
			if ( !npc.IsValid() || npc.Health <= 0 || npc.Informant || npc.Catalogue || npc.ChildSpawn ) continue;
			string label = npc.Kind switch
			{
				"rentacop" => "SECTOR PATROL",
				"hangterrot" => "ROBOT TURRET",
				"scientist" => "MEAN BIO-TECHNICIAN",
				"pod" => "POD ALIEN",
				"proguard" => "STAR SENTINEL",
				"geneticguard" => "HIGH SECURITY\rGENETIC GUARD",
				"mutanthuman1" => "EXPERIMENTAL\rMECH SENTINEL",
				"mutanthuman2" => "EXPERIMENTAL\rMUTANT HUMAN",
				"liquid" => "FLUID ALIEN",
				"swat" => "STAR TROOPER",
				"spidermutant" => "SPIDER MUTANT",
				"breatherbeast" => "BREATHER BEAST",
				"cyborgwarrior" => "CYBORG WARRIOR",
				"reptilianwarrior" => "REPTILIAN WARRIOR",
				"aciddragon" => "ACID DRAGON",
				"mechguardian" => "BIO-MECH GUARDIAN",
				"scanalien" => "SMALL EXPERIMENTAL\rGENETIC ALIEN",
				"lcanalien" => "LARGE EXPERIMENTAL\rGENETIC ALIEN",
				"gurney" => "MUTATED GUARD",
				_ => null
			};
			if ( label != null ) return $" THERE IS\r{label}\r AT {Coords( npc.Position )}  ({origin})";
		}
		foreach ( var item in Bonuses )
		{
			if ( !item.IsValid() || item.Taken ) continue;
			string name = item.Index switch
			{
				62 => "IS A\r MONEY BAG",
				63 => "IS A\r LOOT",
				64 => "ARE FIVE GOLD BARS",
				65 => "IS A\r XYLAN ORB",
				84 => "ARE THREE GOLD BARS",
				85 => "ARE TWO GOLD BARS",
				86 => "IS A\r GOLD BAR",
				_ => null
			};
			if ( name != null ) return $" THERE {name}\r AT {Coords( item.WorldPosition - WorldPosition )}  ({origin})";
		}
		return " YOU HAVE COLLECTED\r ALL TREASURES";
	}
}
