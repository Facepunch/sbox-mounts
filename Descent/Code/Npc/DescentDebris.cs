using System;

namespace Descent;

// descent_debris.lua: independent detached parts, limited to 15 live pieces per scene.
public sealed class DescentDebris : Component
{
	internal float Birth, Mass, Radius;
	bool _launched;
	internal Vector3 Launch;
	protected override void OnFixedUpdate()
	{
		if ( IsProxy || Time.Now < Birth ) return;
		if ( _launched && Time.Now >= Birth + 2 )
		{
			DescentEffects.PlayClip( 2, WorldPosition, Radius * 2.5f );
			GameObject.Destroy();
			return;
		}
		if ( _launched ) return;
		_launched = true;
		Birth = Time.Now;
		GetComponent<ModelRenderer>( true ).Enabled = true;
		GetComponent<BoxCollider>( true ).Enabled = true;
		var body = GameObject.AddComponent<Rigidbody>();
		// descent_debris.lua disables both gravity and drag. Powerup gravity is unrelated.
		body.Gravity = false;
		body.MassOverride = Mass;
		body.LinearDamping = body.AngularDamping = 0;
		body.Velocity = Launch;
		body.AngularVelocity = new Vector3( 150, 300, 525 ) * (MathF.PI / 180);
		body.Sleeping = false;
		if ( Networking.IsActive ) GameObject.NetworkSpawn();
	}
}

public sealed partial class DescentRobot
{
	void BreakUp()
	{
		if ( _parts is null ) return;
		int count = Scene.GetAllComponents<DescentDebris>().Count();
		for ( int i = 1; i < _parts.Length && count < 15; i++ )
		{
			var part = _parts[i];
			if ( !part.IsValid() || part.Model is not { IsError: false } model ) continue;
			var go = new GameObject( true, "Descent debris" ) { WorldTransform = part.WorldTransform };
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.Enabled = false;
			var box = go.AddComponent<BoxCollider>();
			box.Enabled = false;
			box.Center = model.Bounds.Center;
			box.Scale = model.Bounds.Size;
			var debris = go.AddComponent<DescentDebris>();
			debris.Birth = Time.Now + 0.1f;
			debris.Radius = model.Bounds.Size.Length * WorldScale.x / 2;
			debris.Mass = MathF.Max( 1, Info.Mass * debris.Radius / MathF.Max( VisualRadius, 1 ) );
			var outward = part.WorldPosition - WorldPosition;
			if ( outward.LengthSquared < 1 ) outward = Vector3.Random;
			var direction = (outward.Normal + Vector3.Random * 0.45f + Vector3.Up * 0.2f).Normal;
			direction.z = MathF.Max( direction.z, -0.05f );
			debris.Launch = Velocity + direction.Normal * (Game.Random.Float( 10, 40 ) * MovementScale);
			go.Tags.Add( "debris" );
			count++;
		}
	}
}
