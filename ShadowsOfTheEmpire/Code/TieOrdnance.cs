using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Scene-local DATA30 group 1 slots. Only hits on the host deliver damage.
// A last shot and the second death flash can outlive the fighter that made them.
public sealed class TieOrdnance : Component
{
	struct Slot
	{
		internal ModelRenderer View;
		internal GameObject Owner;
		internal Vector3 Direction;
		internal float Life;
		internal bool First, Viper;
		internal TieBank Bank;
	}
	Slot[] bolts, flashes;
	int nextFlash;
	float sample, viperSample, nextIdleCheck;
	Angles error, viperError;
	OutriderAssets frames;
	internal static TieOrdnance For( Scene scene )
	{
		foreach ( var pool in scene.GetAllComponents<TieOrdnance>() )
			if ( pool.IsValid() ) return pool;
		var obj = scene.CreateObject( true );
		obj.Name = "TIE ordnance";
		obj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		return obj.AddComponent<TieOrdnance>();
	}

	ModelRenderer View( string name )
	{
		var obj = new GameObject( GameObject, true, name );
		obj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		return obj.AddComponent<ModelRenderer>();
	}

	internal Vector3 Aim( Vector3 axis, bool viper )
	{
		// 73E958 shares error across the group until a gap longer than .2s.
		if ( viper )
		{
			if ( viperSample == 0 || Time.Now - viperSample > .2f )
				viperError = new Angles( -(int)Game.Random.Float( -2, 2 ), (int)Game.Random.Float( -2, 2 ), 0 );
			return (axis.EulerAngles + viperError).Forward;
		}
		if ( sample == 0 || Time.Now - sample > .2f )
		{
			// The PC stores signed, truncated angular errors, not floats.
			int yaw = (int)Game.Random.Float( -4, 4 );
			int elevation = (int)Game.Random.Float( -4, 4 );
			error = new Angles( -elevation, yaw, 0 );
		}
		return (axis.EulerAngles + error).Forward;
	}

	internal void Launch( GameObject owner, TieBank bank, Vector3 point, Vector3 direction )
	{
		bolts ??= new Slot[10];
		if ( bank.Viper ) viperSample = Time.Now;
		else sample = Time.Now;
		int free = 0;
		while ( free < bolts.Length && bolts[free].Life > 0 ) free++;
		if ( free == bolts.Length ) return;
		ref var slot = ref bolts[free];
		if ( !slot.View.IsValid() ) slot.View = View( "TIE bolt" );
		slot.Viper = bank.Viper;
		slot.Bank = bank;
		slot.View.Model = bank.Beam;
		slot.View.WorldPosition = point;
		slot.View.WorldRotation = Rotation.LookAt( direction ) * Rotation.FromYaw( -90 );
		slot.View.WorldScale = new Vector3( 1,100,1 );
		slot.View.Enabled = true;
		slot.Life = 1;
		slot.Owner = owner;
		slot.Direction = direction;
		slot.First = true;
	}

	internal void Flash( Vector3 point, float size )
	{
		if ( frames?.Explosion == null ) frames = OutriderAssets.Current();
		if ( frames?.Explosion == null ) return;
		flashes ??= new Slot[60];
		ref var slot = ref flashes[nextFlash];
		nextFlash = (nextFlash+1) % flashes.Length;
		if ( !slot.View.IsValid() ) slot.View = View( "TIE blast" );
		slot.View.Model = frames.Explosion[^1];
		slot.View.WorldPosition = point;
		slot.View.WorldScale = Vector3.One * size;
		slot.View.Enabled = true;
		slot.Life = .5f;
	}

	void StepBolt( ref Slot slot )
	{
		var start = slot.View.WorldPosition;
		float step = slot.First ? 100 : 1300 * Time.Delta;
		if ( !slot.First ) slot.Life -= Time.Delta;
		slot.First = false;
		if ( slot.Life >= 0 )
		{
			var ray = Scene.Trace.Ray( start, start + slot.Direction * (step * PcMeshes.Scale) );
			if ( slot.Owner.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( slot.Owner );
			var hit = ray.Run();
			if ( !hit.Hit && slot.Life > 0 )
			{
				slot.View.WorldPosition = hit.EndPosition;
				return;
			}
			if ( hit.Hit )
			{
				if ( Networking.IsHost && hit.GameObject.IsValid() )
				{
					var victim = hit.GameObject.GetComponentInParent<IDamageable>();
					victim?.OnDamage( new DamageInfo( slot.Viper ? 25 : 18, slot.Owner.IsValid() ? slot.Owner : GameObject, GameObject )
						{ Origin = start, Position = hit.EndPosition, Normal = hit.Normal } );
				}
				Flash( hit.EndPosition, 1 );
			}
		}
		slot.Life = 0;
		slot.Owner = null;
		slot.Bank = null;
		slot.View.Enabled = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( frames != null && frames.Explosion == null )
		{
			frames = OutriderAssets.Current();
			foreach ( var flash in flashes )
				if ( flash.View.IsValid() ) flash.View.Model = frames?.Explosion?[^1];
		}
		bool active = false;
		if ( bolts != null )
			for ( int i = 0; i < bolts.Length; i++ )
			{
				ref var bolt = ref bolts[i];
				if ( bolt.Life <= 0 ) continue;
				if ( bolt.Bank?.Beam == null )
				{
					// Mixed TIE and StarViper shots share slots, not a loader.
					bolt.Bank = TieBank.Current( bolt.Viper );
					if ( bolt.Bank?.Beam == null )
					{
						bolt.View.Enabled = false;
						bolt.Owner = null;
						bolt.Life = 0;
						continue;
					}
					bolt.View.Model = bolt.Bank.Beam;
				}
				active = true;
				StepBolt( ref bolt );
			}
		if ( flashes != null )
		{
			for ( int i = 0; i < flashes.Length; i++ )
			{
				ref var fx = ref flashes[i];
				if ( fx.Life <= 0 ) continue;
				active = true;
				fx.Life -= Time.Delta;
				if ( fx.Life <= 0 || frames?.Explosion == null ) { fx.View.Enabled = false; fx.Life = 0; }
				else fx.View.Model = frames.Explosion[Math.Min( 9, (int)(fx.Life / .05f) )];
			}
		}
		if ( active || Time.Now < nextIdleCheck ) return;
		// Reuse the same visuals between passes. Let the bank drain after
		// the last pilot leaves without retaining any fighter references.
		nextIdleCheck = Time.Now + .5f;
		foreach ( var fighter in Scene.GetAllComponents<TieFighter>() )
			if ( fighter.Active ) return;
		GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		// One linear scene mix for all squads. No registry or retained actor
		// references. Limit summed gain even when multiple flights overlap.
		var camera = Scene.Camera;
		float total = 0;
		foreach ( var fighter in Scene.GetAllComponents<TieFighter>() )
			total += fighter.SamplePass( camera );
		float master = total > 1.4f ? 1.4f / total : 1;
		foreach ( var fighter in Scene.GetAllComponents<TieFighter>() )
			fighter.MixPass( master );
		if ( flashes == null || !camera.IsValid() ) return;
		foreach ( var fx in flashes )
			if ( fx.Life > 0 ) fx.View.WorldRotation = Rotation.LookAt( Scene.Camera.WorldPosition - fx.View.WorldPosition ) * Rotation.FromYaw( -90 );
	}

	protected override void OnDestroy()
	{
		frames = null;
		bolts = flashes = null;
	}
}
