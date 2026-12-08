export function registrar(dotnetRef) {
    const avisar = () => dotnetRef.invokeMethodAsync('AlCambiarRed', navigator.onLine);
    window.addEventListener('online', avisar);
    window.addEventListener('offline', avisar);
    return navigator.onLine;
}