using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class MacheteProjectilePrefab( string model, string wake, string sound, float interval,
	string bounce, string stick, string smoke, string wallSound, ThrownMachete.FlightSettings settings, Vector2 alertSize, ThrownMachete.HitSettings impact )
	: Base.WorldModelPrefab( $"models/{model}.vmdl", null )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		var blade = root.AddComponent<ThrownMachete>();
		blade.Flight = settings;
		blade.AlertSize = alertSize;
		blade.Impact = impact;
		blade.BounceEffect = GameObject.GetPrefab( $"mount://{Host.Ident}/{bounce}" );
		blade.StickEffect = GameObject.GetPrefab( $"mount://{Host.Ident}/{stick}" );
		blade.SmokeEffect = GameObject.GetPrefab( $"mount://{Host.Ident}/{smoke}" );
		blade.WallSound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{wallSound}.vsnd" );
		GameObject.GetPrefab( $"mount://{Host.Ident}/{wake}" ).Clone( Transform.Zero, root ).NetworkMode = NetworkMode.Snapshot;
		var flight = root.AddComponent<ProjectileFlightSound>();
		flight.SamplePath = $"mount://{Host.Ident}/sounds/{sound}.vsnd";
		flight.Interval = interval;
	}
}
