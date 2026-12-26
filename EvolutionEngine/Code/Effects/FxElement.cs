namespace EvolutionEngine;

/// <summary>What the parts of an effect have to know when they are made.</summary>
internal sealed record FxContext( WarframeMount Mount, FxLibrary Library )
{
	/// <summary>Multiplies all sizes.</summary>
	public float Scale { get; init; } = 1;
	/// <summary>The velocity of what the effect comes from, in inches per second.</summary>
	public Vector3 Velocity { get; init; }
	/// <summary>Where a beam ends.</summary>
	public Vector3? Target { get; init; }
	/// <summary>The models of the character that the effect is on, or null.</summary>
	public IReadOnlyList<SkinnedModelRenderer> Body { get; init; }
	/// <summary>Whether only the player at this computer sees it, close to the camera.</summary>
	public bool IsFirstPerson { get; init; }
}

/// <summary>One part of an effect that plays. Each has a GameObject of its own, which the player moves and removes.</summary>
public abstract class FxElement : Component
{
	/// <summary>From 0 to 1, for effects that follow a speed or a throttle. Scales how much there is and how bright it is.</summary>
	public float Intensity { get; set; } = 1;

	/// <summary>Whether it is over, and the object can go.</summary>
	public abstract bool IsDone { get; }

	/// <summary>Makes nothing new. What is there ends in its own time.</summary>
	public abstract void Finish();

	/// <returns>Whether there is something to show.</returns>
	internal abstract bool Setup( FxContext context, FxData data );

	/// <summary>Returns null for a part that this mount can't show.</summary>
	internal static FxElement Create( GameObject host, FxContext context, FxData data )
	{
		FxElement element = data.Kind switch
		{
			FxKind.Particles or FxKind.GpuParticles or FxKind.ParticleCaster => host.AddComponent<FxParticles>(),
			FxKind.Decoration => host.AddComponent<FxDecoration>(),
			FxKind.LensFlare => host.AddComponent<FxLensFlare>(),
			FxKind.Light => host.AddComponent<FxLight>(),
			FxKind.Trail => host.AddComponent<FxTrail>(),
			FxKind.Beam => host.AddComponent<FxBeam>(),
			FxKind.Decal => host.AddComponent<FxDecal>(),
			FxKind.Body => host.AddComponent<FxBody>(),
			_ => null
		};
		if ( element is null || element.Setup( context, data ) ) return element;
		element.Destroy();
		return null;
	}
}
