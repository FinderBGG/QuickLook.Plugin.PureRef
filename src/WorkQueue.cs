using System;
using System.Threading;
using System.Threading.Tasks;

namespace QuickLook.Plugin.PureRef
{
    internal static class WorkQueue
    {
        // Shared between all panels, including workers draining after cancellation.
        static readonly SemaphoreSlim Gate=new SemaphoreSlim(1,1);
        internal static int Available {get{return Gate.CurrentCount;}}
        internal static T Run<T>(LoadBudget budget,Func<T> operation)
        {
            budget.Check();
            if(!Gate.Wait(budget.Remaining,budget.Token))throw new TimeoutException();
            try {budget.Check();return operation();}
            finally {Gate.Release();}
        }
        internal static async Task<T> RunAsync<T>(LoadBudget budget,Func<T> operation)
        {
            budget.Check();
            if(!await Gate.WaitAsync(budget.Remaining,budget.Token).ConfigureAwait(false))throw new TimeoutException();
            try
            {
                return await Task.Run(()=>{
                    budget.Check();
                    using(new UiText.Scope(budget.UILanguage))return operation();
                },budget.Token).ConfigureAwait(false);
            }
            finally {Gate.Release();}
        }
    }
}
