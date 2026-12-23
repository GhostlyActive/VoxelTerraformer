using VoxelEngine.MathTools;
using VoxelEngine.World;

namespace Games.InstantCamera;

internal sealed partial class Photograph
{
    /// <summary>
    /// What a frame took out of the world: everything that stood inside it, cut out of the
    /// ground and out of every body in its way. A print that is put down leaves one where it
    /// goes, and so does a photograph that cuts out what it shows. The hole holds on to all it
    /// took, so that it can be filled again: then the place is, block for block, what it was.
    /// </summary>
    public sealed class Hole
    {
        private readonly IBodyHost _host;
        private readonly VoxelWorld.KeptSlabs _terrain;
        private readonly List<(VoxelBody Body, VoxelBody.KeptParts Kept)> _lost = new();
        private readonly List<VoxelBody> _cut = new();
        private bool _filled;

        private Hole(IBodyHost host, FrustumVolume volume, VoxelWorld.KeptSlabs terrain)
        {
            _host = host;
            _terrain = terrain;
            Volume = volume;
        }

        /// <summary>The frame it was cut with</summary>
        public FrustumVolume Volume { get; }

        private CellSet _cutThrough = new();

        /// <summary>
        /// Every block of the ground the frame's faces went through, gone now or not: where
        /// <see cref="Falling"/> starts looking for what the cut left without a hold. Handed
        /// over once; a deep photograph's is too large to keep for as long as the hole is.
        /// </summary>
        public CellSet TakeCutThrough()
        {
            CellSet cut = _cutThrough;
            _cutThrough = new CellSet();
            return cut;
        }

        /// <summary>The bodies that lost something to the hole, those it left nothing of included</summary>
        public IReadOnlyList<VoxelBody> Cut => _cut;

        /// <summary>Bytes held on to for filling the hole again</summary>
        public long KeptBytes
        {
            get
            {
                long bytes = _terrain.MemoryBytes;
                foreach ((_, VoxelBody.KeptParts kept) in _lost) bytes += kept.MemoryBytes;
                return bytes;
            }
        }

        /// <summary>
        /// Cuts away whatever stands inside <paramref name="volume"/>, out of the world and out
        /// of every body standing in it but <paramref name="spared"/>. A body nothing is left
        /// of leaves the world.
        /// </summary>
        public static Hole Carve(IBodyHost host, FrustumVolume volume, float preciseReach, VoxelBody? spared = null)
        {
            var hole = new Hole(host, volume, host.World.Keep(volume));

            host.World.CarveInside(volume, preciseReach, hole._cutThrough);
            foreach (VoxelBody body in host.Bodies.ToList())
            {
                if (body == spared) continue;
                if (body.Keep(volume) is not { } kept) continue;
                if (body.CarveInside(volume, preciseReach) == 0) continue;

                hole._cut.Add(body);
                hole._lost.Add((body, kept));
                if (body.IsEmpty) host.RemoveBody(body);
            }

            return hole;
        }

        /// <summary>
        /// Gives back what the hole took: the world and the bodies it cut into hold again what
        /// they held before, and a body it left nothing of is back. Where a cut body stands is
        /// not changed: that is its own business.
        /// </summary>
        public void Fill()
        {
            if (_filled) throw new InvalidOperationException("This hole was filled already");
            _filled = true;

            foreach ((VoxelBody body, VoxelBody.KeptParts kept) in _lost)
            {
                body.Restore(kept);
                if (_host.Bodies.Contains(body)) continue;

                body.MarkAllDirty();
                _host.AddBody(body);
            }

            _host.World.Restore(_terrain);
        }
    }
}
