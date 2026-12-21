import { ArchitectureSection } from './components/ArchitectureSection'
import { ConsolePreviewSection } from './components/ConsolePreviewSection'
import { EnvironmentsSection } from './components/EnvironmentsSection'
import { Hero } from './components/Hero'
import { LifecycleSection } from './components/LifecycleSection'
import { Navbar } from './components/Navbar'
import { QuickStartFooter } from './components/QuickStartFooter'
import { RoadmapSection } from './components/RoadmapSection'
import { SdkSection } from './components/SdkSection'

export function App() {
  return (
    <div className="min-h-screen bg-[#0d0c0a]">
      <Navbar />
      <main>
        <Hero />
        <EnvironmentsSection />
        <ArchitectureSection />
        <LifecycleSection />
        <ConsolePreviewSection />
        <SdkSection />
        <RoadmapSection />
      </main>
      <QuickStartFooter />
    </div>
  )
}
