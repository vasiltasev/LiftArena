// Native modules don't exist in Node: replace storage with in-memory versions for tests.
jest.mock('@react-native-async-storage/async-storage', () =>
  require('@react-native-async-storage/async-storage/jest/async-storage-mock'),
);

jest.mock('expo-secure-store', () => {
  const store = new Map<string, string>();
  return {
    getItemAsync: jest.fn((key: string) => Promise.resolve(store.get(key) ?? null)),
    setItemAsync: jest.fn((key: string, value: string) => Promise.resolve(void store.set(key, value))),
    deleteItemAsync: jest.fn((key: string) => Promise.resolve(void store.delete(key))),
    __store: store,
  };
});
