namespace Source1.L4d2;

public sealed class WeaponViewModel : L4d.WeaponViewModel
{
	[Property] public string[] MeleeActivities { get; set; }
	internal override bool UsesAdditiveActions => MeleeActivities is { Length: > 0 };

	internal string SwingClip { get; set; }

	protected override IEnumerable<(string Name, bool Loop)> InteractionClips( ModelSequences sequences )
	{
		foreach ( var clip in base.InteractionClips( sequences ) ) yield return clip;
		if ( !UsesAdditiveActions ) yield break;
		yield return (Melee.FindAction( sequences, "ACT_VM_SECONDARYATTACK" ), false);
		foreach ( var activity in MeleeActivities.Distinct() )
			foreach ( var variant in Melee.ActionVariants( Renderer.Model, activity ) )
				yield return (variant.Name, false);
	}

	internal override void PlayShove( ModelSequences sequences )
	{
		var clip = UsesAdditiveActions ? Melee.FindAction( sequences, "ACT_VM_SECONDARYATTACK" ) : sequences.FindActivity( "ACT_VM_MELEE" + ActivitySuffix );
		if ( clip is not null && !TryInterruptReload( clip ) ) OnThrow( clip );
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		if ( SwingClip is { } clip ) PlayMeleeSwing( clip );
		else base.OnAttack( hitPoint, origin );
	}

	protected override string ActionLayerActivity( string activity ) => ActionLayer( activity );

	internal static string ActionLayer( string activity )
	{
		// The original hunting rifle retains its L4D shooting activity in L4D2.
		if ( activity == "ACT_VM_PRIMARYATTACK_SNIPER" ) return LayerActivity( activity );
		return activity?.StartsWith( "ACT_VM_" ) == true && !activity.StartsWith( "ACT_VM_IDLE" ) && !activity.EndsWith( "_LAYER" ) ? activity + "_LAYER" : null;
	}
}
