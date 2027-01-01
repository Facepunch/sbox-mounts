namespace Source1;

[Library]
public static class PropInputs
{
	internal static Doo.Block Build( Component target, string input )
	{
		var name = input.ToLowerInvariant();
		if ( name == "break" && target.GetComponent<Prop>( true ).IsValid() )
			return Break( new Doo.LiteralExpression { LiteralValue = target.GameObject } );
		var motion = name is "enablemotion" or "disablemotion";
		if ( !motion && !(target is ModelPhysics && name is "enable" or "disable") ) return null;

		var method = motion ? nameof( SetMotion ) : nameof( SetEnabled );
		return new Doo.InvokeBlock
		{
			InvokeType = Doo.InvokeType.Static,
			Member = $"{typeof( PropInputs ).FullName}.{method}",
			Arguments = [new Doo.LiteralExpression { LiteralValue = target.GameObject },
				new Doo.LiteralExpression { LiteralValue = name is "enable" or "enablemotion" }]
		};
	}

	internal static Doo.Block Break( Doo.Expression target ) => new Doo.InvokeBlock
	{
		InvokeType = Doo.InvokeType.Static,
		Member = $"{typeof( PropInputs ).FullName}.{nameof( BreakProp )}",
		Arguments = [target]
	};

	public static void BreakProp( GameObject target )
	{
		if ( target.IsValid() ) target.GetComponent<Prop>()?.Kill();
	}

	public static void SetEnabled( GameObject target, bool enabled )
	{
		if ( target.IsValid() ) target.Enabled = enabled;
	}

	public static void SetMotion( GameObject target, bool enabled )
	{
		if ( !target.IsValid() ) return;
		if ( target.GetComponent<ModelPhysics>( true ) is { } group )
			group.MotionEnabled = enabled;
		else if ( target.GetComponent<Rigidbody>( true ) is { } body )
			body.MotionEnabled = enabled;
	}
}
