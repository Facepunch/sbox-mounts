using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// One of Crazy Balloons' twenty (FUN_004E5380). It bounces about, and once something touches it it bursts: it flies up, twice
/// the size, and is gone after twenty ticks (FUN_004E4E50, FUN_004E52D0).
/// </summary>
public sealed class CrazyTaxiBalloon : Component, Component.ICollisionListener
{
	const float Tick = Conv.Scale * 60;
	/// <summary>How large it's drawn, whole and burst (0x005A0738, 0x005A073C).</summary>
	const float Size = 2.4f, BurstSize = 4.8f;

	[Property] public Model Burst { get; set; }
	[RequireComponent] public Rigidbody Body { get; set; }
	TimeSince _burst;
	bool _hit;

	internal static void Make( CrazyTaxiMount host, GameObject parent, Vector3 at, Color paint, int stage )
	{
		var go = new GameObject( parent, true, "balloon" );
		go.WorldPosition = Conv.Position( at );
		go.WorldScale = Size;
		var look = go.AddComponent<ModelRenderer>();
		look.Model = host.LoadAt( 0x0C46F828, stage );
		look.Tint = paint;
		// Its shape, weight and bounce: row 17 of 0x013E8FC8. It keeps 0.995 of its speed a tick and falls by 1/6 of a unit (0x005A0728, 0x005A0730)
		var solid = go.AddComponent<SphereCollider>();
		solid.Radius = 12 * Conv.Scale / Size;
		solid.Elasticity = 0.9f;
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = 60;
		body.GravityScale = 3600 / 6f * Conv.Scale / 800;
		body.LinearDamping = 0.005f * 60;
		body.AngularDamping = 0.005f * 60;
		go.AddComponent<CrazyTaxiBalloon>().Burst = host.LoadAt( 0x0C5E1998, stage );
	}

	void ICollisionListener.OnCollisionStart( Sandbox.Collision collision )
	{
		// By a car, or anyone; not by the ground or another balloon
		var other = collision.Other.GameObject;
		if ( _hit || !other.IsValid() || collision.Other.Body is not { MotionEnabled: true } || other.GetComponent<CrazyTaxiBalloon>().IsValid() ) return;
		_hit = true;
		_burst = 0;
		Effects.Play( Scene, 0x020FA9, WorldPosition );
	}

	protected override void OnUpdate()
	{
		if ( !_hit ) return;
		if ( _burst > 20 / 60f ) { GameObject.Destroy(); return; }
		if ( WorldScale.x == BurstSize ) return;
		var look = GetComponent<ModelRenderer>();
		if ( Burst is not null ) look.Model = Burst;
		GetComponent<SphereCollider>().Enabled = false;
		WorldScale = BurstSize;
		Body.Velocity += Vector3.Up * 5 * Tick;
	}
}
