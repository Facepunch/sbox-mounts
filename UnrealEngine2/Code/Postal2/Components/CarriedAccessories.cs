using System.Collections.Generic;
using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class CarriedAccessories : Component
{
	[Property] public List<GameObject> Items { get; set; } = [];
	[Property] public float Spin { get; set; }

	internal void Drop()
	{
		var velocity = GetComponent<Rigidbody>()?.Velocity ?? Vector3.Zero;
		foreach ( var item in Items )
		{
			if ( !item.IsValid() ) continue;
			item.SetParent( null, true );
			// The shape supplies mass for the fall. Dropped accessories pass through the world.
			var bounds = item.GetComponent<ModelRenderer>().Model.Bounds;
			var shape = item.AddComponent<BoxCollider>();
			shape.Center = bounds.Center;
			shape.Scale = bounds.Size;
			shape.ColliderFlags = ColliderFlags.IgnoreTraces;
			var body = item.AddComponent<Rigidbody>();
			body.PhysicsBody.EnableSolidCollisions = false;
			if ( Scene.PhysicsWorld.Gravity.Length is > 0 and var gravity ) body.GravityScale = 1000 * Units.InchesPerUnit / gravity;
			body.Velocity = velocity + Vector3.Up * (Game.Random.Float( 200, 400 ) * Units.InchesPerUnit);
			body.AngularVelocity = new( SpinRate(), SpinRate(), SpinRate() );
			item.AddComponent<TemporaryEffect>();
		}
		Items.Clear();

		float SpinRate() => Game.Random.Float( -Spin, Spin );
	}
}
