import { Routes, Route, Link } from 'react-router-dom'
import Catalogue from './pages/Catalogue'
import WorkDetail from './pages/WorkDetail'

export default function App() {
  return (
    <>
      <header className="topbar">
        <Link to="/" className="brand">BiblioFlow</Link>
        <nav>
          <Link to="/">Catalogue</Link>
        </nav>
      </header>
      <main className="container">
        <Routes>
          <Route path="/" element={<Catalogue />} />
          <Route path="/books/:id" element={<WorkDetail />} />
        </Routes>
      </main>
    </>
  )
}