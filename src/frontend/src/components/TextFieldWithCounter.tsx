import TextField, { type TextFieldProps } from '@mui/material/TextField';

type Props = Omit<TextFieldProps, 'value' | 'onChange' | 'error'> & {
  value: string;
  onChange: (value: string) => void;
  maxLength: number;
  serverError?: string;
};

/**
 * Text field with a visible "n / max" counter. Over-limit text is shown as an error and is never truncated
 * (D18): the user must shorten it, and the server rejects it as well.
 */
export function TextFieldWithCounter({ value, onChange, maxLength, serverError, helperText, ...rest }: Props) {
  const over = value.length > maxLength;
  const counter = `${value.length} / ${maxLength}`;
  const message = serverError ?? (over ? `Too long by ${value.length - maxLength} characters — shorten it (text is never truncated).` : helperText);
  return (
    <TextField
      {...rest}
      value={value}
      onChange={(e) => onChange(e.target.value)}
      error={over || Boolean(serverError)}
      helperText={
        <span style={{ display: 'flex', justifyContent: 'space-between', gap: 16 }}>
          <span>{message}</span>
          <span aria-label={`${value.length} of ${maxLength} characters`}>{counter}</span>
        </span>
      }
      fullWidth
    />
  );
}
