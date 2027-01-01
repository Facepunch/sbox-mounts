namespace Source1;

/// <summary>Hammer phys_constraint welds two physics objects in their initial pose.</summary>
[Hide]
public sealed class MapFixedConstraint : Component, IMapInput, IMapOutputs
{
	[Property] public FixedJoint Joint { get; set; }
	[Property] public GameObject Anchor { get; set; }
	[Property] public GameObject Other { get; set; }

	[Property] public Doo OnBreak { get; set; }

	void IMapOutputs.Wire( System.Func<string, bool, Doo> output ) => OnBreak = output( "OnBreak", true );

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"break" or "constraintbroken" => this.Call( nameof( Break ) ),
		"turnon" => this.Call( nameof( TurnOn ) ),
		"turnoff" => this.Call( nameof( TurnOff ) ),
		_ => null
	};

	public void Break() => Joint.Break();

	protected override void OnStart()
	{
		Joint.OnBreak = () =>
		{
			if ( Networking.IsHost ) RunDoo( OnBreak, c => c.SetArgument( "user", GameObject ) );
		};
	}

	public void TurnOn() => Enabled = true;
	public void TurnOff() => Enabled = false;

	protected override void OnDisabled()
	{
		if ( Joint.IsValid() ) Joint.Enabled = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Anchor.IsValid() || !Anchor.Active || Other is not null && (!Other.IsValid() || !Other.Active) )
		{
			Joint.Enabled = false;
			return;
		}

		if ( Joint.Enabled ) return;
		var anchor = PhysicsObject( Anchor );
		var other = PhysicsObject( Other );
		if ( !anchor.IsValid() || Other is not null && !other.IsValid() ) return;
		// The joint needs a rigid body on the anchor side. Static geometry can
		// be the other endpoint even when the engine batches it with the world.
		if ( other?.GetComponent<Rigidbody>() is not null && anchor.GetComponent<Rigidbody>() is null )
			(anchor, other) = (other, anchor);

		// Anchor the weld at the first body. The automatic midpoint can be far
		// from a small ragdoll bone when it is mounted on a large static prop.
		Joint.Attachment = Sandbox.Joint.AttachmentMode.LocalFrames;
		Joint.LocalFrame1 = Sandbox.Joint.GetBodyLocalFrame( anchor, anchor.WorldTransform );
		Joint.LocalFrame2 = other is null ? anchor.WorldTransform : Sandbox.Joint.GetBodyLocalFrame( other, anchor.WorldTransform );
		Joint.AnchorBody = anchor;
		Joint.Body = other;
		Joint.Enabled = true;
	}

	// ModelPhysics creates its rigid bodies only when a ragdoll becomes active.
	// Source uses the first physics object for a named ragdoll attachment.
	static GameObject PhysicsObject( GameObject target )
	{
		if ( target?.GetComponent<ModelPhysics>() is not { } model ) return target;
		return model.Bodies.Count == 0 ? null : model.Bodies[0].Component?.GameObject;
	}
}
