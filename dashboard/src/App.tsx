import { NavLink, Route, Routes } from 'react-router-dom';
import { deviceName, useDevice } from './device';
import { Home } from './pages/Home';
import { LivePage } from './pages/LivePage';
import { Ride } from './pages/Ride';
import { Sessions } from './pages/Sessions';

export function App() {
  const { devices, device, select } = useDevice();
  return (
    <>
      <header>
        <nav aria-label="Principal">
          <NavLink to="/" end>Inicio</NavLink>
          <NavLink to="/sessions">Salidas</NavLink>
          <NavLink to="/live">En vivo</NavLink>
        </nav>
        {devices.length > 1 && (
          <select aria-label="Dispositivo" value={device?.id} onChange={(e) => select(e.target.value)}>
            {devices.map((d) => <option key={d.id} value={d.id}>{deviceName(d)}</option>)}
          </select>
        )}
      </header>
      <main>
        <Routes>
          <Route path="/" element={<Home />} />
          <Route path="/sessions" element={<Sessions />} />
          <Route path="/sessions/:id" element={<Ride />} />
          <Route path="/live" element={<LivePage />} />
          <Route path="*" element={<p>No encontrado.</p>} />
        </Routes>
      </main>
    </>
  );
}
