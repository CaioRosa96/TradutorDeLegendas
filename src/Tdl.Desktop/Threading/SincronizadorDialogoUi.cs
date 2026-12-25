using Avalonia.Threading;

namespace Tdl.Desktop.Threading;

/// <summary>
/// Sincronização declarativa entre threads de trabalho e a UI thread via Dispatcher e TaskCompletionSource.
/// </summary>
public static class SincronizadorDialogoUi
{
    public static T ExecutarDialogo<T>(Func<Task<T>> dialogoUiAsync, T valorPadrao)
    {
        try
        {
            if (Dispatcher.UIThread.CheckAccess())
                return valorPadrao;

            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    var resultado = await dialogoUiAsync();
                    tcs.TrySetResult(resultado);
                }
                catch (Exception)
                {
                    tcs.TrySetResult(valorPadrao);
                }
            });

            return tcs.Task.GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            return valorPadrao;
        }
    }

    public static void Despachar(Action acao)
    {
        if (Dispatcher.UIThread.CheckAccess())
            acao();
        else
            Dispatcher.UIThread.Post(acao);
    }
}
