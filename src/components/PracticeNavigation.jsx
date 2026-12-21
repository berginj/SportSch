export default function PracticeNavigation({ active }) {
  return <nav className="workflow-switch" aria-label="Practice workflows">
    <a className={active === "booking" ? "workflow-switch__item is-active" : "workflow-switch__item"} href="#practice" aria-current={active === "booking" ? "page" : undefined}>Book current space</a>
    <a className={active === "preferences" ? "workflow-switch__item is-active" : "workflow-switch__item"} href="#practice-signup" aria-current={active === "preferences" ? "page" : undefined}>Rank historical preferences</a>
  </nav>;
}
