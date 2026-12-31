using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class Jetpack
{
	GameObject pack;
	Model fittedBody;
	Transform spineSocket;
	bool fitted;
	SoundHandle motor;
	float motorSpeed, emission, noticeUntil;
	bool emitting;
	struct Plume
	{
		internal ModelRenderer Renderer;
		internal float Remaining, Duration;
		internal Vector3 Velocity;
	}
	// Two emissions every three 50 Hz updates with at most .2 seconds of life.
	Plume[] plumes;
	int cursor;
	JetFlight noise;

	void CreateView()
	{
		pack = new GameObject( false, "SOTE worn jetpack" );
		pack.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		pack.AddComponent<ModelRenderer>().Model = bank.Pack;
		opacity = 1;
	}

	void ClearView()
	{
		ReleasePose();
		motor?.Stop();
		motor = null;
		motorSpeed = emission = noticeUntil = 0;
		emitting = false;
		if ( pack.IsValid() ) pack.Destroy();
		pack = null;
		fittedBody = null;
		fitted = false;
		if ( plumes != null )
			foreach ( var p in plumes )
				if ( p.Renderer.IsValid() ) p.Renderer.GameObject.Destroy();
		plumes = null;
		cursor = 0;
	}

	void Fit( Model body )
	{
		fittedBody = body;
		fitted = false;
		Transform spine = default, neck = default;
		foreach ( var bone in body.Bones.AllBones )
		{
			if ( bone.Name == "spine_2" ) spine = bone.LocalTransform;
			else if ( bone.Name == "neck_0" ) neck = bone.LocalTransform;
		}
		if ( spine.Scale == Vector3.Zero || neck.Scale == Vector3.Zero ) return;
		// Measure the neck line once in the bind pose. The live neck and
		// the player's aim can rotate independently of the upper torso.
		var origin = spine.Position.WithZ( neck.Position.z - bank.Pack.Bounds.Maxs.z );
		spineSocket = spine.ToLocal( new Transform( origin + Vector3.Backward * 3, Rotation.Identity ) );
		fitted = true;
	}

	void Pose()
	{
		var renderer = attached.Renderer;
		if ( !renderer.IsValid() || renderer.Model == null ||
			attached.GetComponentInParent<Snowspeeder>().IsValid() ||
			attached.GetComponentInParent<Outrider>().IsValid() )
		{
			pack.Enabled = false;
			return;
		}
		if ( fittedBody != renderer.Model ) Fit( renderer.Model );
		Transform spine = default;
		var bike = attached.GetComponentInParent<Swoop>();
		if ( !fitted || (!(bike.IsValid() && bike.TryRiderSpine( renderer, out spine )) &&
			!renderer.TryGetBoneTransform( "spine_2", out spine )) )
		{
			pack.Enabled = false;
			return;
		}
		pack.WorldTransform = spine.ToWorld( spineSocket );
		pack.Enabled = attached.IsProxy || attached.ThirdPerson;
	}

	protected override void OnPreRender()
	{
		if ( !attached.IsValid() || !attached.Active || !pack.IsValid() || bank == null || bank.Retired ) return;
		AnimateFlight();
		Pose();
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return;
		if ( plumes != null )
			foreach ( var p in plumes )
				if ( p.Remaining > 0 && p.Renderer.IsValid() )
					p.Renderer.WorldRotation = Rotation.LookAt( camera.WorldPosition - p.Renderer.WorldPosition ) * Rotation.FromYaw( -90 );
		if ( attached.IsProxy || (opacity <= 0 && FaultUntil <= Time.Now) || ConsoleSystem.GetValue( "sandbox.hud_draw", "True" ) == "False" ) return;
		using var painter = camera.BeginHud();
		if ( FaultUntil > Time.Now ) bank.Hud.DrawMalfunction( painter, Time.Now % 1 );
		bank.Hud.Draw( painter, flight.Fuel, opacity, Flying, Thrust, noticeUntil - Time.Now, ref noise, Swimming, WaterPhase );
	}

	void UpdateEffects()
	{
		if ( !Flying && overriding ) StopFlightPose();
		if ( !Flying && motorSpeed <= 0 && !emitting ) return;
		if ( Flying && motorSpeed < 1 ) motorSpeed += 2 * Time.Delta;
		if ( Thrust && motorSpeed < 1.5f ) motorSpeed += 5 * Time.Delta;
		else if ( !Thrust && Flying ) motorSpeed = Math.Min( 1, motorSpeed );
		if ( !Flying ) motorSpeed = Math.Max( 0, motorSpeed - .25f * Time.Delta );
		if ( motorSpeed <= 0 )
		{
			motor?.Stop();
			motor = null;
		}
		else if ( bank.Motor != null )
		{
			if ( motor == null )
			{
				motor = Sound.Play( bank.Motor, attached.WorldPosition );
				if ( motor != null ) motor.ListenLocal = !attached.IsProxy;
			}
			if ( motor != null )
			{
				motor.Pitch = (motorSpeed+.5f)*(Swimming ? .1f : .2f);
				if ( attached.IsProxy ) motor.Position = attached.WorldPosition;
				float flutter = Flying && flight.Fuel < 5.99f ? .5f + noise.Roll() : 1;
				motor.Volume = motorSpeed * flutter * 15000 / 32700;
			}
		}
		if ( emitting )
		{
			emitting = false;
			for ( int i=0; i<plumes.Length; i++ )
			{
				ref var p = ref plumes[i];
				if ( p.Remaining <= 0 ) continue;
				p.Remaining -= Time.Delta;
				if ( p.Remaining <= 0 ) { p.Renderer.Enabled = false; continue; }
				emitting = true;
				p.Renderer.WorldPosition += p.Velocity * Time.Delta;
				p.Renderer.Model = bank.Exhaust[(int)((1-p.Remaining/p.Duration)*bank.Exhaust.Length)];
			}
		}
		if ( !Flying ) { emission = 0; return; }
		emission -= Time.Delta;
		if ( emission > 0 ) return;
		emission += .06f;
		Pose();
		if ( !pack.Enabled || !attached.Body.IsValid() ) return;
		var position = pack.WorldPosition + pack.WorldRotation * bank.Pack.Bounds.Center.WithZ( bank.Pack.Bounds.Mins.z );
		var velocity = attached.Body.Velocity;
		bool rise = velocity.z > 0;
		// 44B47F..44B4BF branches straight to the final emit, skipping the
		// additional dry thrust plume even when the thrust bit is set.
		if ( Swimming )
		{
			Emit( position, Vector3.Zero, .75f, rise ? .2f : .1f, new Color32(16,200,16,(byte)(rise ? 84 : 64)) );
			return;
		}
		Emit( position, Vector3.Zero, .75f, rise ? .2f : .1f, new Color32(255,137,0,(byte)(rise ? 84 : 64)) );
		if ( Thrust ) Emit( position, -velocity*.1f, 1, .2f, new Color32(100,200,255,84) );
	}

	void Emit( Vector3 origin, Vector3 velocity, float scale, float duration, Color tint )
	{
		emitting = true;
		plumes ??= new Plume[8];
		ref var p = ref plumes[cursor];
		cursor = (cursor+1)%plumes.Length;
		if ( !p.Renderer.IsValid() )
		{
			var obj = new GameObject( true, "SOTE jet exhaust" );
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			p.Renderer = obj.AddComponent<ModelRenderer>();
		}
		p.Renderer.Model = bank.Exhaust[0];
		p.Renderer.WorldPosition = origin;
		p.Renderer.WorldScale = Vector3.One * scale;
		p.Duration = p.Remaining = duration;
		p.Velocity = velocity;
		p.Renderer.Enabled = true;
		p.Renderer.SceneObject?.Attributes.Set( "SoteExhaust", new Vector4( tint.r, tint.g, tint.b, tint.a ) );
	}
}
