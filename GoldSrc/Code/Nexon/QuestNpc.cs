namespace GoldSrc.Nexon;

[Title( "Counter-Strike Nexon Quest NPC" )]
public sealed class QuestNpc : Actor, Component.IPressable
{
	StudioSequence _talk;
	StudioSequence[] _idles = [];
	[Sync( SyncFlags.FromHost )] int IdleChoice { get; set; }

	internal override void OnModelLoaded( ModelLoader loader )
	{
		_talk = loader.Sequences.ElementAtOrDefault( Data.TalkSequence );
		_idles = Data.IdleSequences?.Where( index => index >= 0 && index < loader.Sequences.Count )
			.Select( index => loader.Sequences[index] ).ToArray() ?? [];
	}

	internal override IEnumerable<StudioSequence> ExtraSequences => _idles.Append( _talk );
	internal override StudioSequence RestSequence => _idles.ElementAtOrDefault( IdleChoice ) ?? base.RestSequence;

	bool CanTalk => _talk is not null && Health > 0;
	bool IPressable.CanPress( IPressable.Event e ) => CanTalk;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => CanTalk ? new( "Talk", "chat", null ) : null;
	bool IPressable.Press( IPressable.Event e )
	{
		Talk( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Talk( GameObject source )
	{
		if ( CanTalk && UsePlayer( source ).IsValid() && Action != _talk.Name )
			PlayAction( _talk );
	}

	internal override void FinishMovementCycle()
	{
		if ( _idles.Length > 1 ) IdleChoice = Game.Random.Int( 0, _idles.Length - 1 );
	}
}
