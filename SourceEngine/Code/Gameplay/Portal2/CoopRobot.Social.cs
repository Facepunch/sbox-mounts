using Sandbox.Npcs;

namespace Source1.Portal2;

partial class CoopRobot
{
	public enum Reaction : byte { Hello, Amused, Puzzled, Alarm }
	[Sync( SyncFlags.FromHost )] GameObject Attention { get; set; }
	GameObject threat, replyTo, lastGuest;
	TimeUntil braveAgain, warnAgain, replyAt, nextEncounter, checkAround, lookAway;
	bool approaching;
	bool Scared => threat.IsValid() && braveAgain > 0;

	bool Nearby( GameObject other ) => other.IsValid() && WorldPosition.DistanceSquared( other.WorldPosition ) < 500 * 500;

	void Alarm( GameObject source )
	{
		if ( Scared ) return;
		threat = source;
		braveAgain = 4;
		warnAgain = 12;
		Express( Reaction.Alarm, source );
		EndCurrentSchedule();
	}

	void UpdateSocial()
	{
		if ( Health <= 0 || checkAround > 0 ) return;
		checkAround = Game.Random.Float( 0.4f, 0.8f );
		if ( lookAway <= 0 || !Attention.IsValid() || !IsLiveTarget( Attention ) || LeaderOutOfReach ) { Attention = null; approaching = false; }
		if ( Scared ) return;
		if ( threat is not null )
		{
			threat = null;
			EndCurrentSchedule();
		}
		if ( !Senses.IsValid() ) return;
		if ( warnAgain <= 0 && Senses.FindBestTarget() is { } enemy && Nearby( enemy ) )
		{
			Alarm( enemy );
			return;
		}
		if ( LeaderOutOfReach ) return;
		if ( replyTo is not null )
		{
			if ( replyAt > 0 ) return;
			var speaker = replyTo;
			replyTo = null;
			if ( Nearby( speaker ) && IsLiveTarget( speaker ) )
				Express( Reaction.Amused, speaker );
			return;
		}
		if ( approaching )
		{
			if ( WorldPosition.Distance( Attention.WorldPosition ) > 120 || Animation.MoveVelocity.Length > 5 ) return;
			var guest = Attention;
			var partner = guest.GetComponent<CoopRobot>();
			if ( partner.IsValid() && !partner.Scared && !partner.LeaderOutOfReach )
			{
				partner.approaching = false;
				partner.Attention = partner.replyTo = GameObject;
				partner.lookAway = 6;
				partner.replyAt = 2.5f;
				partner.EndCurrentSchedule();
			}
			Express( Reaction.Hello, guest );
			if ( guest.GetComponent<CombatNpc>() is { } actor && actor.Speech.IsValid() && actor.Speech.CanSpeak )
				NpcVoice.Say( actor, actor.Voice, VoiceLine.Greet, GameObject );
			return;
		}
		if ( nextEncounter > 0 || Attention.IsValid() ) return;
		GameObject other = null;
		Consider( Senses.FindNearestVisible( "npc" ) );
		Consider( Senses.FindNearestVisible( "player" ) );
		if ( !other.IsValid() ) return;
		if ( other.GetComponent<CoopRobot>() is { } robot )
		{
			robot.Attention = GameObject;
			robot.lookAway = 8;
			robot.EndCurrentSchedule();
		}

		Attention = other;
		approaching = true;
		lookAway = 8;
		nextEncounter = Game.Random.Float( 7, 11 );
		EndCurrentSchedule();

		void Consider( GameObject guest )
		{
			if ( !Nearby( guest ) || !IsLiveTarget( guest ) || GetDisposition( guest ) is Disposition.Hostile or Disposition.Fearful ) return;
			if ( Leader.IsValid() && Leader.WorldPosition.DistanceSquared( guest.WorldPosition ) > 140 * 140 ) return;
			if ( guest.GetComponent<CoopRobot>() is { } bot && (bot.Scared || bot.LeaderOutOfReach || bot.Attention.IsValid()) ) return;
			if ( !other.IsValid() || other == lastGuest || guest != lastGuest && WorldPosition.DistanceSquared( guest.WorldPosition ) < WorldPosition.DistanceSquared( other.WorldPosition ) )
				other = guest;
		}
	}

	void Express( Reaction reaction, GameObject audience )
	{
		replyTo = null;
		approaching = false;
		Attention = audience;
		lookAway = 4;
		nextEncounter = Game.Random.Float( 7, 11 );
		if ( reaction != Reaction.Alarm ) lastGuest = audience;
		ShowGesture( reaction );
		var sound = reaction switch
		{
			Reaction.Alarm => IsAtlas ? "ballbot.ballbot_watch_out_01" : "eggbot.egg_uhohheadsup",
			Reaction.Puzzled => IsAtlas ? "ballbot.ballbot_confusion_01" : "eggbot.egg_uhoh_01",
			Reaction.Amused => IsAtlas ? "ballbot.laugh" : "eggbot.egg_deviouslaugh_01",
			_ => IsAtlas ? "ballbot.ballbot_hello_question_01" : "eggbot.egg_overhere_01"
		};
		NpcVoice.PlaySoundScript( this, sound );
	}
}
