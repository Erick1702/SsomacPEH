const DB_NAME = 'ssomac';
const DB_VERSION = 1;
let dbPromise;

function abrir() {
    dbPromise ??= new Promise((resolve, reject) => {
        const req = indexedDB.open(DB_NAME, DB_VERSION);
        req.onupgradeneeded = () => {
            const db = req.result;
            db.createObjectStore('kv', { keyPath: 'key' });
            db.createObjectStore('plantillas', { keyPath: 'versionId' });
            db.createObjectStore('activos', { keyPath: 'id' });
            db.createObjectStore('registros', { keyPath: 'id' })
                .createIndex('estadoLocal', 'estadoLocal');
            db.createObjectStore('adjuntos', { keyPath: 'id' })
                .createIndex('registroId', 'registroId');
        };
        req.onsuccess = () => resolve(req.result);
        req.onerror = () => { dbPromise = null; reject(req.error); };
    });
    return dbPromise;
}

async function transaccion(stores, modo, trabajo) {
    const db = await abrir();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(stores, modo);
        let resultado;
        tx.oncomplete = () => resolve(resultado);
        tx.onerror = () => reject(tx.error);
        tx.onabort = () => reject(tx.error);
        const r = trabajo(tx);
        if (r instanceof IDBRequest) r.onsuccess = () => { resultado = r.result; };
    });
}

export const get = (store, key) =>
    transaccion(store, 'readonly', tx => tx.objectStore(store).get(key));

export const getAll = (store) =>
    transaccion(store, 'readonly', tx => tx.objectStore(store).getAll());

export const getAllByIndex = (store, index, valor) =>
    transaccion(store, 'readonly', tx => tx.objectStore(store).index(index).getAll(valor));

export const count = (store) =>
    transaccion(store, 'readonly', tx => tx.objectStore(store).count());

export const put = (store, valor) =>
    transaccion(store, 'readwrite', tx => { tx.objectStore(store).put(valor); });

export const putMany = (store, valores) =>
    transaccion(store, 'readwrite', tx => {
        const os = tx.objectStore(store);
        valores.forEach(v => os.put(v));
    });

export const removeMany = (store, keys) =>
    transaccion(store, 'readwrite', tx => {
        const os = tx.objectStore(store);
        keys.forEach(k => os.delete(k));
    });

// Todo en una sola transacción: o se aplica completo o no se aplica
export const replaceAll = (store, valores) =>
    transaccion(store, 'readwrite', tx => {
        const os = tx.objectStore(store);
        os.clear();
        valores.forEach(v => os.put(v));
    });

export const aplicarCambios = (store, puts, deletes) =>
    transaccion(store, 'readwrite', tx => {
        const os = tx.objectStore(store);
        puts.forEach(v => os.put(v));
        deletes.forEach(k => os.delete(k));
    });

export async function pedirPersistencia() {
    if (navigator.storage?.persist) {
        return (await navigator.storage.persisted()) || (await navigator.storage.persist());
    }
    return false;
}