namespace Source1.Bgt;

[Hide]
public sealed class RestrainedPose : CreatureBehaviour
{
	Character _character;
	string _sleep, _glue, _shock;

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		_character = GetComponent<Character>();
		_sleep = sequences.FindActivity( "ACT_GUARD_SLEEP" ) ?? sequences.FindActivity( "ACT_STUNNED" );
		_glue = sequences.FindActivity( "ACT_STUCK_GLUE" );
		_shock = sequences.FindActivity( "ACT_TAZERED" );
	}

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices => [(_sleep, true), (_glue, true), (_shock, true)];
	public override string Animation => _character.SleepUntil > 0 ? _sleep : _character.Tazered ? _shock : _character.GluedUntil > 0 ? _glue : null;
}
