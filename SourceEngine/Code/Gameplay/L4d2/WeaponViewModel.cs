namespace Source1.L4d2;

public sealed class WeaponViewModel : L4d.WeaponViewModel
{
	[Property] public string[] MeleeActivities { get; set; }
	internal override bool UsesAdditiveActions => MeleeActivities is { Length: > 0 };

	internal string SwingClip { get; set; }
	string _shove;

	protected override IEnumerable<(string Name, bool Loop)> InteractionClips( ModelSequences sequences )
	{
		foreach ( var clip in base.InteractionClips( sequences ) ) yield return clip;
		var shoveActivity = "ACT_VM_MELEE" + ActivitySuffix;
		_shove = UsesAdditiveActions ? Melee.FindAction( sequences, "ACT_VM_SECONDARYATTACK" )
			: Melee.FindAction( sequences, shoveActivity ) ?? sequences.FindGesture( ActionLayer( shoveActivity ) );
		yield return (_shove, false);
		if ( !UsesAdditiveActions ) yield break;
		foreach ( var activity in MeleeActivities.Distinct() )
			foreach ( var variant in Melee.ActionVariants( Renderer.Model, activity ) )
				yield return (variant.Name, false);
	}

	internal override void PlayShove( ModelSequences sequences )
	{
		if ( _shove is not null && !TryInterruptReload( _shove ) ) OnThrow( _shove );
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		if ( SwingClip is { } clip ) PlayMeleeSwing( clip );
		else base.OnAttack( hitPoint, origin );
	}

	internal override SourceModelSequenceData[] ActionVariants( ModelSequences lookup, ModelClips clips, string name ) =>
		name == _shove && lookup.Get( name ) is { Delta: true } shove ? [shove] : base.ActionVariants( lookup, clips, name );

	protected override string ActionLayerActivity( string activity ) => ActionLayer( activity );

	internal static string ActionLayer( string activity )
	{
		// The original hunting rifle retains its L4D shooting activity in L4D2.
		if ( activity == "ACT_VM_PRIMARYATTACK_SNIPER" ) return LayerActivity( activity );
		return activity?.StartsWith( "ACT_VM_" ) == true && !activity.StartsWith( "ACT_VM_IDLE" ) && !activity.EndsWith( "_LAYER" ) ? activity + "_LAYER" : null;
	}
}
