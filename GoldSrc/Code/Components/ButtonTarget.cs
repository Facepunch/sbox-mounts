using Sandbox;

namespace GoldSrc.Maps;

[Title( "GoldSrc Button Target" )]
[Category( "GoldSrc" )]
public sealed class ButtonTarget : MapEntity, Component.IPressable, Component.IDamageable
{
	[Property] public BrushAppearance Appearance { get; set; }
	[Property] public bool UseEnabled { get; set; }
	[Property] public bool StartOn { get; set; }
	[Property] public Doo OnTurnOn { get; set; }
	[Property] public Doo OnTurnOff { get; set; }
	internal bool IsOn { get; private set; }

	protected override void OnStart() => SetOn( StartOn );

	internal void SetOn( bool on )
	{
		IsOn = on;
		if ( Appearance.IsValid() ) Appearance.Frame = on ? 1 : 0;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger ) return;
		SetOn( !IsOn );
		Fire( IsOn ? OnTurnOn : OnTurnOff, activator );
	}

	public override void TurnOn( GameObject activator = null )
	{
		if ( !IsOn ) Trigger( activator );
	}

	public override void TurnOff( GameObject activator = null )
	{
		if ( IsOn ) Trigger( activator );
	}

	public override void ChangeTarget( string target )
	{
		Target = target;
		if ( !Map.IsValid() ) return;
		OnTurnOn = Map.BuildOutput( Target, UseType.On );
		OnTurnOff = Map.BuildOutput( Target, UseType.Off );
	}

	void IDamageable.OnDamage( in DamageInfo damage ) => Trigger( damage.Attacker );
	bool IPressable.CanPress( IPressable.Event e ) => UseEnabled && CanTrigger;
	bool IPressable.Press( IPressable.Event e )
	{
		if ( !UseEnabled || !CanTrigger ) return false;
		Trigger( e.Source.GameObject );
		return true;
	}
}
