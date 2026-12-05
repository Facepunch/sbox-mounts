using System;

namespace Source1.Vtmb;

/// <summary>
/// Bloodlines tags its creatures' attacks <c>ACT_MELEE_ATTACK</c> where HL2 uses <c>ACT_MELEE_ATTACK1</c>, and models such as
/// the dogs and the cat carry several of them. Each attack picks one of those clips, so the creature uses its own swings
/// without a prefab having to name a sequence label.
/// </summary>
[Title( "Bloodlines Melee Activity" )]
[Category( "Source 1" )]
public sealed class MeleeActivity : CreatureBehaviour
{
	const string Activity = "ACT_MELEE_ATTACK";

	string[] _attacks = [];

	protected override void OnConfigure( Model model, ModelSequences sequences ) =>
		_attacks = sequences.All.Where( s => !s.Delta && !s.Looping && string.Equals( s.Activity, Activity, StringComparison.OrdinalIgnoreCase )
			&& model.AnimationClips().ContainsKey( s.Name ) ).Select( s => s.Name ).Distinct().ToArray();

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices => _attacks.Select( name => (name, false) );

	public override string TranslateActivity( string activity ) =>
		activity == "ACT_MELEE_ATTACK1" && _attacks.Length > 0 ? Game.Random.FromArray( _attacks ) : null;
}
