using System;
using System.Globalization;

namespace Source1;

[Hide]
public sealed class MapTimer : Component, IMapInput, IMapOutputs
{
	[Property] public float Interval { get; set; }
	[Property] public bool Disabled { get; set; }
	[Property] public Doo OnTimer { get; set; }
	TimeUntil _next;

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnTimer = output( "OnTimer", false );

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enable" => this.Call( nameof( StartTimer ) ),
		"disable" => this.Call( nameof( StopTimer ) ),
		_ => null
	};

	public void StartTimer()
	{
		Disabled = false;
		_next = Interval;
	}

	public void StopTimer() => Disabled = true;

	protected override void OnStart() => _next = Interval;

	protected override void OnFixedUpdate()
	{
		if ( Disabled || !Networking.IsHost || Interval <= 0 || _next > 0 || OnTimer is null ) return;
		_next = Interval;
		RunDoo( OnTimer );
	}
}

[Hide]
public sealed class MapCounter : Component, IMapInput, IMapOutputs
{
	[Property] public float Value { get; set; }
	[Property] public float Minimum { get; set; }
	[Property] public float Maximum { get; set; }
	[Property] public bool Disabled { get; set; }
	[Property] public Doo OnHitMax { get; set; }
	[Property] public Doo OnHitMin { get; set; }
	[Property] public Doo OutValue { get; set; }

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		OnHitMax = output( "OnHitMax", true );
		OnHitMin = output( "OnHitMin", true );
		OutValue = output( "OutValue", true );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		var name = input.ToLowerInvariant();
		if ( name is "enable" or "disable" )
			return this.Call( nameof( SetDisabled ), new Doo.LiteralExpression { LiteralValue = name == "disable" } );
		if ( name is not ("add" or "subtract" or "setvalue") || !float.TryParse( parameter, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount ) || !float.IsFinite( amount ) ) return null;
		return this.Call( name == "setvalue" ? nameof( SetValue ) : nameof( Add ),
			new Doo.LiteralExpression { LiteralValue = name == "subtract" ? -amount : amount }, MapInputs.User( hasUser ) );
	}

	public void SetDisabled( bool disabled ) => Disabled = disabled;
	public void Add( float amount, GameObject user ) => SetValue( Value + amount, user );

	public void SetValue( float value, GameObject user )
	{
		if ( Disabled ) return;
		var previous = Value;
		Value = Maximum > Minimum ? Math.Clamp( value, Minimum, Maximum ) : value;
		if ( Maximum > Minimum && previous != Value )
		{
			if ( Value == Maximum ) RunDoo( OnHitMax, c => c.SetArgument( "user", user ) );
			else if ( Value == Minimum ) RunDoo( OnHitMin, c => c.SetArgument( "user", user ) );
		}
		if ( OutValue is null ) return;
		RunDoo( OutValue, c =>
		{
			c.SetArgument( "user", user );
			c.SetArgument( "value", Value.ToString( CultureInfo.InvariantCulture ) );
		} );
	}
}

[Hide]
public sealed class MapCompare : Component, IMapInput, IMapOutputs
{
	[Property] public float Value { get; set; }
	[Property] public float CompareValue { get; set; }
	[Property] public Doo OnEqualTo { get; set; }
	[Property] public Doo OnNotEqualTo { get; set; }
	[Property] public Doo OnGreaterThan { get; set; }
	[Property] public Doo OnLessThan { get; set; }

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		OnEqualTo = output( "OnEqualTo", true );
		OnNotEqualTo = output( "OnNotEqualTo", true );
		OnGreaterThan = output( "OnGreaterThan", true );
		OnLessThan = output( "OnLessThan", true );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		var name = input.ToLowerInvariant();
		if ( name == "compare" ) return this.Call( nameof( Compare ), MapInputs.User( hasUser ) );
		if ( name == "setcomparevalue" ) return this.Call( nameof( SetCompareValue ), MapInputs.Parameter( parameter ) );
		if ( name is not ("setvalue" or "setvaluecompare") ) return null;
		return this.Call( nameof( SetValue ), MapInputs.Parameter( parameter ),
			new Doo.LiteralExpression { LiteralValue = name == "setvaluecompare" }, MapInputs.User( hasUser ) );
	}

	static bool TryNumber( string text, out float value ) =>
		float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out value ) && float.IsFinite( value );

	public void SetCompareValue( string text )
	{
		if ( TryNumber( text, out var value ) ) CompareValue = value;
	}

	public void SetValue( string text, bool compare, GameObject user )
	{
		if ( !TryNumber( text, out var value ) ) return;
		Value = value;
		if ( compare ) Compare( user );
	}

	public void Compare( GameObject user )
	{
		var value = Value;
		var reference = CompareValue;
		if ( value == reference ) Fire( OnEqualTo );
		else
		{
			Fire( OnNotEqualTo );
			Fire( value > reference ? OnGreaterThan : OnLessThan );
		}

		void Fire( Doo output )
		{
			if ( output is null ) return;
			RunDoo( output, c =>
			{
				c.SetArgument( "user", user );
				c.SetArgument( "value", value.ToString( CultureInfo.InvariantCulture ) );
			} );
		}
	}
}

[Hide]
public sealed class MapCase : Component, IMapInput, IMapOutputs
{
	public sealed class Entry
	{
		public int Index { get; set; }
		public string Value { get; set; }
		public Doo Output { get; set; }
	}

	[Property] public List<Entry> Cases { get; set; } = [];
	[Property] public Doo OnDefault { get; set; }

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		foreach ( var entry in Cases ) entry.Output = output( $"OnCase{entry.Index:D2}", true );
		OnDefault = output( "OnDefault", true );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) =>
		input.Equals( "InValue", StringComparison.OrdinalIgnoreCase ) ? this.Call( nameof( Select ),
			MapInputs.Parameter( parameter ),
			MapInputs.User( hasUser ) ) : null;

	public void Select( string value, GameObject user )
	{
		var entry = Cases.FirstOrDefault( x => x.Value.Equals( value, StringComparison.OrdinalIgnoreCase ) );
		RunDoo( entry is null ? OnDefault : entry.Output, c => c.SetArgument( "user", user ) );
	}
}
