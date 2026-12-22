using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>What the cars and the photographs need of the scene their bodies stand in</summary>
internal interface IBodyHost
{
    VoxelWorld World { get; }
    IReadOnlyList<VoxelBody> Bodies { get; }
    void AddBody(VoxelBody body);

    /// <summary>Out of the scene for good: whatever was built to show the body is let go of</summary>
    void RemoveBody(VoxelBody body);

    /// <summary>Out of the scene, but ready to be added again just as it is</summary>
    void WithdrawBody(VoxelBody body);
}
