using Sandbox;

namespace Mgs2Tanker;

/// <summary>Carry the ripples past the moving ship. The surface extends
/// beyond the fog and wraps by one tile, keeping the waterline fixed.</summary>
public sealed class TankerSea : Component
{
	internal const float Period = 512;
	float _offset;

	protected override void OnUpdate()
	{
		_offset = (_offset + Time.Delta * 94) % Period;
		LocalPosition = Vector3.Left * -_offset;
	}
}
