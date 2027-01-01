using System;

namespace Source1;

/// <summary>Hammer phys_convert releases named dynamic props into the physics simulation.</summary>
[Hide]
public sealed class MapPhysicsConverter : Component, IMapInput, IMapOutputs
{
	[Property] public List<GameObject> Targets { get; set; } = [];
	[Property] public bool StartAsleep { get; set; }
	[Property] public bool Debris { get; set; }
	[Property] public float MassOverride { get; set; }
	[Property] public Doo OnConvert { get; set; }

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) =>
		input.Equals( "ConvertTarget", StringComparison.OrdinalIgnoreCase ) ? this.Call( nameof( ConvertTarget ), MapInputs.User( hasUser ) ) : null;

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnConvert = output( "OnConvert", true );

	public void ConvertTarget( GameObject user )
	{
		if ( !Networking.IsHost ) return;
		RunDoo( OnConvert, c => c.SetArgument( "user", user ) );

		foreach ( var target in Targets )
		{
			if ( !target.IsValid() || target.GetComponent<Rigidbody>( true ).IsValid() ) continue;
			var prop = target.GetComponent<Prop>( true );
			var model = prop?.Model ?? target.GetComponent<ModelRenderer>( true )?.Model;
			if ( model?.Physics is not { Parts.Count: 1 } ) continue;

			// Keep the entity and its children so existing map outputs still resolve.
			target.Parent = Scene;
			target.IsStatic = false;
			target.Tags.Remove( "world" );
			if ( Debris ) target.Tags.Add( MapProp.DebrisTag );

			if ( prop.IsValid() )
			{
				prop.StartAsleep = StartAsleep;
				prop.IsStatic = false;
			}
			else
			{
				// A non-solid prop_dynamic has a renderer but no collider.
				var collider = target.GetOrAddComponent<ModelCollider>();
				collider.Static = false;
				collider.Model = model;
			}

			var body = target.GetOrAddComponent<Rigidbody>();
			if ( MassOverride > 0 ) body.MassOverride = MassOverride;
			if ( StartAsleep ) body.Sleeping = true;
			PropAirDrag.Attach( target, model );
			if ( target.Network.Active ) target.Network.Refresh();
		}
	}
}
