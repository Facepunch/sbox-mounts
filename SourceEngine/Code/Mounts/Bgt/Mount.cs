namespace Source1.Bgt;

public sealed partial class Mount : SourceGameMount
{
	public override long AppId => 2450;
	public override string Ident => "bgt";
	public override string Title => "Bloody Good Time";
	protected override string ContentDirectory => "pm";
	protected internal override ViewModelMotion.Settings ViewModelMovement { get; } = new( BobCycle: 0.8f, ForwardBob: 0.4f,
		SideBob: 0.2f, BobAcceleration: 320, TurnSway: 5, SwayDelay: 0 );
	// Steam depot archives include the game directory in every entry.
	private protected override string ArchiveRoot => "pm/";

	internal override void PlayNpcEvent( Sandbox.Npcs.BaseNpc npc, SourceModelSequenceData sequence, SourceModelSequenceData.Event evt, AnimationPlayer player )
	{
		if ( evt.Id is 6004 or 6005 && npc is Character { Voice: "Guard" } guard )
			guard.Step( evt.Id == 6004, sequence.Activity == "ACT_RUN" );
	}
}
