namespace Source1.Hl2;

public sealed class PlayerAlly : CombatNpc
{
	// Allies use the wound response for both light and heavy hits.
	private protected override void PlayDamageVoice( DamageInfo hit, bool heavy, GameObject instigator ) =>
		NpcVoice.Say( this, Voice, VoiceLine.Pain );
}
