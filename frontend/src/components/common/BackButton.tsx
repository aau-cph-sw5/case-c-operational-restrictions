import type { ComponentProps } from "react";
import { useNavigate } from "react-router-dom";
import { ChevronLeft } from "lucide-react";
import { Button } from "@/components/ui/button";
import { restrictionTexts as t } from "@/lib/restrictionTexts";
import { cn } from "@/lib/utils";

interface BackButtonProps {
  /** Route to navigate to when no onClick is given. Defaults to the restriction list. */
  to?: string;
  label?: string;
  onClick?: () => void;
  disabled?: boolean;
  size?: ComponentProps<typeof Button>["size"];
  ariaLabel?: string;
  className?: string;
}

export function BackButton(props: BackButtonProps) {
  // Only wire up navigation when the button actually navigates, so the
  // component also works outside a Router when onClick is provided.
  if (props.onClick) {
    return <BackButtonView {...props} onClick={props.onClick} />;
  }
  return <NavigatingBackButton {...props} />;
}

function NavigatingBackButton({
  to = "/restrictions",
  ...props
}: BackButtonProps) {
  const navigate = useNavigate();
  return <BackButtonView {...props} onClick={() => navigate(to)} />;
}

function BackButtonView({
  label = t.back,
  onClick,
  disabled,
  size,
  ariaLabel,
  className,
}: BackButtonProps & { onClick: () => void }) {
  return (
    <Button
      type="button"
      variant="ghost"
      size={size}
      disabled={disabled}
      aria-label={ariaLabel}
      onClick={onClick}
      className={cn(
        "-ml-2 gap-1 self-start text-base font-medium text-[#2563EB] hover:text-[#2563EB]",
        className,
      )}
    >
      <ChevronLeft aria-hidden />
      {label}
    </Button>
  );
}
