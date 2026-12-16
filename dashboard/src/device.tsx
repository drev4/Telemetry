import { createContext, useContext, useState, type ReactNode } from 'react';
import { useDevices, type Device } from './api';

interface Ctx { devices: Device[]; device: Device | undefined; select: (id: string) => void }
const DeviceContext = createContext<Ctx>({ devices: [], device: undefined, select: () => {} });
export const useDevice = () => useContext(DeviceContext);

export function DeviceProvider({ children }: { children: ReactNode }) {
  const { data = [] } = useDevices();
  const [id, select] = useState<string>();
  const device = data.find((d) => d.id === id) ?? data[0];
  return <DeviceContext.Provider value={{ devices: data, device, select }}>{children}</DeviceContext.Provider>;
}

export const deviceName = (d: Device) => d.model ? `${d.model}${d.year ? ` (${d.year})` : ''}` : d.id;
