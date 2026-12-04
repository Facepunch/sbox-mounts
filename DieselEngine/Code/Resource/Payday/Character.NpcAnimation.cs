namespace Diesel;

partial class PaydayCharacter
{
	// Build clips/graphs lazily for rigs surviving a hotload with new animation plans.
	internal void ConfigureAnimations( BundleDatabase db, IReadOnlyDictionary<string, NpcAnimationPlan> plans )
	{
		foreach ( var (name, plan) in plans )
			if ( !Clips.ContainsKey( name ) )
				Clips[name] = new AnimationFile( db.Find( "animation", plan.Source )
					?? throw new InvalidDataException( $"Missing NPC animation: {plan.Source}" ) );
		AnimationPlans = plans;
	}
}
