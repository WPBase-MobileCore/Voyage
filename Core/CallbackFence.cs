using System;
using System.Threading.Tasks;

namespace Voyage
{
    // Close admission before cancellation. A callback owns its lease through
    // deferral completion, even if the media pipeline rejects the sample.
    internal sealed class CallbackFence
    {
        readonly object gate=new object();
        readonly TaskCompletionSource<bool> drained=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool closed;
        int count;

        public bool Enter()
        {
            lock(gate)
            {
                if(closed)return false;
                count++;
                return true;
            }
        }

        public void Leave()
        {
            lock(gate)
            {
                if(count==0)throw new InvalidOperationException();
                if(--count==0 && closed)drained.TrySetResult(true);
            }
        }

        public Task Close()
        {
            lock(gate)
            {
                closed=true;
                if(count==0)drained.TrySetResult(true);
                return drained.Task;
            }
        }
    }
}
